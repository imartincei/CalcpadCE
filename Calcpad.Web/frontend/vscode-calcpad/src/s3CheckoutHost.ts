import * as vscode from 'vscode';
import * as os from 'os';
import * as path from 'path';
import { isCompiledPath, s3Translator } from 'calcpad-frontend';
import type { CalcpadApiClient, S3CheckoutHost, S3Conflict, S3EditorDoc, S3ResolveChoice } from 'calcpad-frontend';
import { CalcpadCompiledEditorProvider } from './calcpadCompiledEditorProvider';

export interface S3HostDeps {
    client: () => CalcpadApiClient | undefined;
    compiled: () => CalcpadCompiledEditorProvider | undefined;
    /** Entered values or forms a save would not include. */
    blocked: (docKey: string, compiled: boolean) => boolean;
}

const SERVER_SCHEME = 'calcpad-s3-server';
const serverTexts = new Map<string, string>();
let diffSeq = 0;

export function registerS3ServerTexts(): vscode.Disposable {
    return vscode.workspace.registerTextDocumentContentProvider(SERVER_SCHEME, {
        provideTextDocumentContent: uri => serverTexts.get(uri.toString()) ?? '',
    });
}

const samePath = (a: string, b: string) => process.platform === 'win32'
    ? a.toLowerCase() === b.toLowerCase()
    : a === b;

const sameFile = (uri: vscode.Uri, file: string) => uri.scheme === 'file' && samePath(uri.fsPath, file);

function tabsOf(file: string): vscode.Tab[] {
    return vscode.window.tabGroups.all.flatMap(group => group.tabs).filter(({ input }) =>
        (input instanceof vscode.TabInputText || input instanceof vscode.TabInputCustom) && sameFile(input.uri, file)
        || input instanceof vscode.TabInputTextDiff && sameFile(input.modified, file));
}

async function readDisk(file: string): Promise<string | null> {
    try {
        return new TextDecoder().decode(await vscode.workspace.fs.readFile(vscode.Uri.file(file)));
    } catch {
        return null;
    }
}

function compiledDocument(deps: S3HostDeps, provider: CalcpadCompiledEditorProvider, uri: vscode.Uri,
    locale: string | undefined): S3EditorDoc {
    const activate = () => vscode.commands.executeCommand(
        'vscode.openWith', uri, CalcpadCompiledEditorProvider.viewType);
    const text = () => provider.textWithValues(uri) ?? null;
    const blocked = () => deps.blocked(uri.toString(), true);
    return {
        text,
        unsaved: () => provider.isDirty(uri),
        blocked,
        async save() {
            await activate();
            await vscode.commands.executeCommand('workbench.action.files.save');
            return !provider.isDirty(uri);
        },
        async close(expected) {
            if (text() !== expected || blocked()) return false;
            if (provider.isDirty(uri)) {
                await activate();
                if (text() !== expected) return false;
                await vscode.commands.executeCommand('workbench.action.revertAndCloseActiveEditor');
            }
            await vscode.window.tabGroups.close(tabsOf(uri.fsPath));
            return true;
        },
        async reload(expected) {
            // VS Code's revert skips a clean custom editor, so it is re-read directly
            if (!provider.isDirty(uri)) return provider.reload(uri);
            await activate();
            if (text() !== expected) return false;
            await vscode.commands.executeCommand('workbench.action.files.revert');
            return provider.reverted(uri);
        },
        // Entered values stay as they are
        keep: async () => {},
        diverged: () => provider.markDiverged(uri, locale),
    };
}

function textDocument(deps: S3HostDeps, document: vscode.TextDocument): S3EditorDoc {
    const file = document.uri.fsPath;
    const activate = () => vscode.window.showTextDocument(document, { preview: false });
    const text = () => document.isClosed ? null : document.getText();
    const blocked = () => deps.blocked(document.uri.toString(), false);
    const plain = (value: string) => value.replace(/\r\n?/g, '\n');
    /** Loads the file, and returns the text it dropped if a key was pressed while VS Code was reverting. */
    const revert = async (disk: string): Promise<string | null> => {
        let typed: string | null = null;
        let dropped: string | null = null;
        const watch = vscode.workspace.onDidChangeTextDocument(({ document: changed, contentChanges }) => {
            if (changed !== document || !contentChanges.length) return;
            const now = document.getText();
            if (plain(now) !== plain(disk)) typed = now;
            else [typed, dropped] = [null, typed];
        });
        try {
            await vscode.commands.executeCommand('workbench.action.files.revert');
        } finally {
            watch.dispose();
        }
        return plain(document.getText()) === plain(disk) ? dropped : null;
    };
    const replace = async (next: string) => {
        const edit = new vscode.WorkspaceEdit();
        edit.replace(document.uri, document.validateRange(new vscode.Range(0, 0, document.lineCount, 0)), next);
        await vscode.workspace.applyEdit(edit);
    };
    return {
        text,
        unsaved: () => document.isDirty,
        blocked,
        save: async () => await document.save() && !document.isDirty,
        async close(expected) {
            if (text() !== expected || blocked()) return false;
            if (document.isDirty) {
                await activate();
                if (text() !== expected) return false;
                await vscode.commands.executeCommand('workbench.action.revertAndCloseActiveEditor');
            }
            await vscode.window.tabGroups.close(tabsOf(file));
            return true;
        },
        async reload(expected) {
            if (!tabsOf(file).length) return true;
            await activate();
            const disk = await readDisk(file);
            // A clean document may have reloaded itself already
            if (!document.isDirty && document.getText() === disk) return true;
            // Nothing may be awaited between this check and the revert
            if (document.getText() !== expected) return false;
            const typed = await revert(disk ?? '');
            if (typed === null) return true;
            await replace(typed);
            return false;
        },
        async keep(merge) {
            const disk = await readDisk(file);
            if (disk === null) return;
            await activate();
            const current = document.getText();
            const next = merge ? merge(current, disk) : current;
            if (next === disk && current === disk) return;
            // Loading the new file and putting the text back avoids a "newer on disk" save conflict
            const typed = await revert(disk);
            const last = typed === null ? next : merge ? merge(typed, disk) : typed;
            if (document.getText() !== last) await replace(last);
        },
        // VS Code reports the conflict at the next save
        diverged: () => {},
    };
}

async function showConflict(conflict: S3Conflict, locale: string | undefined): Promise<S3ResolveChoice | null> {
    const t = s3Translator(locale);
    const choices: [S3ResolveChoice, string][] =
        [['mine', t('Keep Mine')], ['theirs', t('Keep Theirs')], ['both', t('Keep Both')]];
    const labels = choices.map(([, label]) => label);
    let picked: string | undefined;
    if (conflict.theirs === null) {
        picked = await vscode.window.showWarningMessage(conflict.message, { modal: true }, ...labels);
    } else {
        const left = vscode.Uri.from({ scheme: SERVER_SCHEME, path: `/${conflict.key}`, query: String(++diffSeq) });
        serverTexts.set(left.toString(), conflict.theirs);
        const right = vscode.Uri.file(conflict.path);
        await vscode.commands.executeCommand('vscode.diff', left, right,
            t('{key}: server (theirs) and yours (mine)', { key: conflict.key }), { preview: false });
        // Not modal, so the diff can be read while it is open
        picked = await vscode.window.showWarningMessage(conflict.message, ...labels);
        await vscode.window.tabGroups.close(vscode.window.tabGroups.all.flatMap(group => group.tabs).filter(
            ({ input }) => input instanceof vscode.TabInputTextDiff && input.original.toString() === left.toString()));
        serverTexts.delete(left.toString());
    }
    return choices.find(([, label]) => label === picked)?.[0] ?? null;
}

export function createS3CheckoutHost(deps: S3HostDeps, locale: string | undefined): S3CheckoutHost {
    return {
        async send(method, route, body) {
            const client = deps.client();
            return client
                ? client.s3Request(method, route, body)
                : { status: 0, data: { error: s3Translator(locale)('No CalcpadCE server is available.') } };
        },
        find(file) {
            if (isCompiledPath(file)) {
                const provider = deps.compiled();
                const uri = vscode.Uri.file(file);
                return provider?.sourceFor(uri) === undefined ? null : compiledDocument(deps, provider, uri, locale);
            }
            const document = vscode.workspace.textDocuments.find(d => sameFile(d.uri, file));
            return document ? textDocument(deps, document) : null;
        },
        async open(file) {
            await vscode.commands.executeCommand('vscode.open', vscode.Uri.file(file), { preview: false });
        },
        whileFrozen: (_path, task) => task(),
        async confirm(_title, message, choices) {
            const picked = await vscode.window.showWarningMessage(message, { modal: true }, ...choices.map(c => c.label));
            return choices.find(c => c.label === picked)?.id ?? null;
        },
        async pickKeepAs(suggestedName, extension) {
            const folder = vscode.workspace.workspaceFolders?.[0]?.uri.fsPath ?? os.homedir();
            const picked = await vscode.window.showSaveDialog({
                defaultUri: vscode.Uri.file(path.join(folder, suggestedName)),
                filters: { [extension || '*']: [extension || '*'] },
            });
            if (!picked) return null;
            const file = picked.fsPath;
            return file.toLowerCase().endsWith(`.${extension.toLowerCase()}`) ? file : `${file}.${extension}`;
        },
        read: readDisk,
        conflict: conflict => showConflict(conflict, locale),
        alert: message => void vscode.window.showWarningMessage(message),
    };
}
