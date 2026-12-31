import * as monaco from 'monaco-editor';
import type { EditorGroup } from '../editor/editor-group';
import type { TabState } from '../tabs/tab-manager';
import type { ConvertResult, LintResponse } from 'calcpad-frontend/types/api';
import { checkResult, renderResult } from './agent-report';

/** What the agent tools need from main.ts's editor groups. */
export interface AgentEditorContext {
    groups(): EditorGroup[];
    activeGroup(): EditorGroup;
    openFile(path: string): Promise<void>;
    /** Opens an empty, unsaved tab for a worksheet that does not exist on disk yet. */
    createDocument(path: string): void;
    /** Closes a worksheet's tab without saving. */
    closeDocument(path: string): void;
    /** Saves a tab that has a file path; false if it has none or the save failed. */
    saveDocument(group: EditorGroup, tabId: string): Promise<boolean>;
    pathExists(path: string): Promise<boolean>;
    lint(content: string, sourceFilePath?: string): Promise<LintResponse | null>;
    /** Runs a worksheet as a print report with line anchors, never firing `#write`. */
    run(content: string, sourceFilePath?: string): Promise<ConvertResult | null>;
}

export interface DocRef {
    group: EditorGroup;
    tab: TabState;
    model: monaco.editor.ITextModel;
}

export interface PreparedEdit {
    doc: DocRef;
    original: string;
    modified: string;
    summary: string;
    /** The worksheet changed since this conversation last read it. */
    stale?: boolean;
}

/** Text a conversation last read or wrote, per editor model. */
export type ReadLog = WeakMap<monaco.editor.ITextModel, string>;

export const STALE_NOTE = 'This worksheet changed since you last read it, by the user or another conversation. Call get_document before relying on its text or line numbers.';

function changedSinceRead(log: ReadLog, doc: DocRef): boolean {
    const seen = log.get(doc.model);
    return seen !== undefined && seen !== doc.model.getValue();
}

function withStaleNote<T extends object>(log: ReadLog, doc: DocRef, result: T): T | T & { stale: string } {
    return changedSinceRead(log, doc) ? { ...result, stale: STALE_NOTE } : result;
}

/** A new worksheet; its tab is opened only once the edit is accepted. */
export interface PreparedCreate {
    create: string;
    original: '';
    modified: string;
    summary: string;
}

export type ProposedEdit = PreparedEdit | PreparedCreate;

type Args = Record<string, unknown>;

function samePath(a: string, b: string): boolean {
    const norm = (p: string) => p.replace(/\\/g, '/').replace(/\/+$/, '');
    return norm(a) === norm(b) || norm(a).toLowerCase() === norm(b).toLowerCase();
}

export function findDoc(ctx: AgentEditorContext, ref: unknown): DocRef {
    if (typeof ref !== 'string' || !ref.trim()) {
        const group = ctx.activeGroup();
        const tab = group.tabs.activeTab;
        const model = group.tabs.activeModel;
        if (!tab || !model) throw new Error('No worksheet is open.');
        return { group, tab, model };
    }
    const order = [ctx.activeGroup(), ...ctx.groups().filter(g => g !== ctx.activeGroup())];
    for (const group of order) {
        for (const tab of group.tabs.all) {
            if (tab.id === ref || (tab.filePath && samePath(tab.filePath, ref))) {
                const model = group.tabs.modelForTab(tab.id);
                if (model) return { group, tab, model };
            }
        }
    }
    throw new Error(`"${ref}" is not open in Calcpad. Use list_open_documents, or open_document to open it.`);
}

function isAbsolutePath(ref: string): boolean {
    return ref.startsWith('/') || /^[A-Za-z]:[\\/]/.test(ref) || ref.startsWith('\\\\');
}

/** Like findDoc, but opens a worksheet given by absolute path when it is not open yet. */
export async function resolveDoc(ctx: AgentEditorContext, ref: unknown): Promise<DocRef> {
    try {
        return findDoc(ctx, ref);
    } catch (err) {
        if (typeof ref !== 'string' || !isAbsolutePath(ref.trim())) throw err;
    }
    const path = (ref as string).trim();
    if (!await ctx.pathExists(path)) {
        throw new Error(`"${path}" does not exist. To create it, call propose_edit with this path and the full \`text\`.`);
    }
    await ctx.openFile(path);
    try {
        return findDoc(ctx, path);
    } catch {
        throw new Error(`Could not open "${path}" in Calcpad. Check that the file exists.`);
    }
}

function describe(doc: DocRef) {
    return {
        id: doc.tab.id,
        title: doc.tab.title,
        path: doc.tab.filePath,
        dirty: doc.tab.dirty,
        lineCount: doc.model.getLineCount(),
    };
}

function listOpenDocuments(ctx: AgentEditorContext) {
    const active = ctx.activeGroup();
    const seen = new Set<monaco.editor.ITextModel>();
    const out: unknown[] = [];
    for (const group of [active, ...ctx.groups().filter(g => g !== active)]) {
        for (const tab of group.tabs.all) {
            const model = group.tabs.modelForTab(tab.id);
            if (!model || seen.has(model)) continue;
            seen.add(model);
            out.push({
                id: tab.id,
                title: tab.title,
                path: tab.filePath,
                dirty: tab.dirty,
                active: group === active && tab.id === group.tabs.activeId,
            });
        }
    }
    return out;
}

const SEVERITY: Record<number, string> = {
    [monaco.MarkerSeverity.Error]: 'error',
    [monaco.MarkerSeverity.Warning]: 'warning',
    [monaco.MarkerSeverity.Info]: 'info',
    [monaco.MarkerSeverity.Hint]: 'hint',
};

function getDiagnostics(doc: DocRef) {
    const markers = monaco.editor.getModelMarkers({ resource: doc.model.uri });
    return {
        path: doc.tab.filePath ?? doc.tab.title,
        diagnostics: markers.map(m => ({
            source: m.owner === 'calcpad-run' ? 'runtime' : 'linter',
            severity: SEVERITY[m.severity] ?? 'info',
            line: m.startLineNumber,
            column: m.startColumn,
            endLine: m.endLineNumber,
            endColumn: m.endColumn,
            code: typeof m.code === 'string' ? m.code : m.code?.value,
            message: m.message.replace(/^\[(Linter|Runtime)\] /, ''),
        })),
    };
}

function getSelection(ctx: AgentEditorContext) {
    const group = ctx.activeGroup();
    const model = group.tabs.activeModel;
    const tab = group.tabs.activeTab;
    const selection = group.editor.getSelection();
    if (!model || !tab || !selection) throw new Error('No worksheet is open.');
    return {
        path: tab.filePath ?? tab.title,
        startLine: selection.startLineNumber,
        startColumn: selection.startColumn,
        endLine: selection.endLineNumber,
        endColumn: selection.endColumn,
        text: model.getValueInRange(selection),
    };
}

function countOccurrences(haystack: string, needle: string): number {
    let count = 0;
    for (let i = haystack.indexOf(needle); i !== -1; i = haystack.indexOf(needle, i + needle.length)) count++;
    return count;
}

/** Builds the proposed text without changing the editor (it may open the worksheet). Throws a message the agent can act on. */
export async function prepareEdit(ctx: AgentEditorContext, args: Args, log: ReadLog): Promise<ProposedEdit> {
    const summary = typeof args.summary === 'string' ? args.summary : '';
    const path = typeof args.path === 'string' ? args.path.trim() : '';
    if (path && isAbsolutePath(path) && !isOpen(ctx, path) && !await ctx.pathExists(path)) {
        if (typeof args.text !== 'string' || !args.text) {
            throw new Error(`"${path}" does not exist. To create it, give the full \`text\`.`);
        }
        return { create: path, original: '', modified: args.text, summary };
    }
    const doc = await resolveDoc(ctx, args.path);
    const original = doc.model.getValue();
    let modified: string;
    if (typeof args.text === 'string') {
        if (original.trim() && log.get(doc.model) !== original) {
            throw new Error('The worksheet changed since you last read it, or you have not read it with get_document. Call get_document and redo the edit on the current text, so changes by the user or another conversation are kept.');
        }
        modified = args.text;
    } else if (Array.isArray(args.edits) && args.edits.length) {
        modified = original;
        args.edits.forEach((edit, i) => {
            const oldText = (edit as Args)?.oldText;
            const newText = (edit as Args)?.newText;
            if (typeof oldText !== 'string' || typeof newText !== 'string' || !oldText) {
                throw new Error(`Edit ${i + 1} needs non-empty oldText and a newText string.`);
            }
            const count = countOccurrences(modified, oldText);
            if (count !== 1) {
                throw new Error(`Edit ${i + 1}: oldText was found ${count} times; it must match exactly once. Re-read the document with get_document.`);
            }
            modified = modified.replace(oldText, () => newText);
        });
    } else {
        throw new Error('Provide either `edits` or the full `text`.');
    }
    if (modified === original) throw new Error('The proposed edit does not change the document.');
    return { doc, original, modified, summary, stale: changedSinceRead(log, doc) };
}

function isOpen(ctx: AgentEditorContext, path: string): boolean {
    try {
        findDoc(ctx, path);
        return true;
    } catch {
        return false;
    }
}

/** Opens the tab for an accepted new worksheet so the edit can be applied to it. */
export function materialize(ctx: AgentEditorContext, edit: ProposedEdit): PreparedEdit {
    if (!('create' in edit)) return edit;
    ctx.createDocument(edit.create);
    return { doc: findDoc(ctx, edit.create), original: '', modified: edit.modified, summary: edit.summary };
}

/** Applies only the changed span so undo, cursor and folding survive. */
export function applyEdit(edit: PreparedEdit): void {
    const { model } = edit.doc;
    if (model.isDisposed()) throw new Error('The worksheet was closed.');
    if (model.getValue() !== edit.original) throw new Error('The worksheet changed while the edit was being reviewed.');
    const { original, modified } = edit;
    let start = 0;
    while (start < original.length && start < modified.length && original[start] === modified[start]) start++;
    let endOld = original.length;
    let endNew = modified.length;
    while (endOld > start && endNew > start && original[endOld - 1] === modified[endNew - 1]) {
        endOld--;
        endNew--;
    }
    const from = model.getPositionAt(start);
    const to = model.getPositionAt(endOld);
    model.pushStackElement();
    model.pushEditOperations(
        [],
        [{ range: new monaco.Range(from.lineNumber, from.column, to.lineNumber, to.column), text: modified.slice(start, endNew) }],
        () => null,
    );
    model.pushStackElement();
}

export async function runEditorTool(ctx: AgentEditorContext, tool: string, args: Args, log: ReadLog): Promise<unknown> {
    switch (tool) {
        case 'list_open_documents':
            return listOpenDocuments(ctx);
        case 'get_document': {
            const doc = await resolveDoc(ctx, args.path);
            const text = doc.model.getValue();
            log.set(doc.model, text);
            return { ...describe(doc), text };
        }
        case 'get_selection':
            return getSelection(ctx);
        case 'get_diagnostics': {
            const doc = await resolveDoc(ctx, args.path);
            return withStaleNote(log, doc, getDiagnostics(doc));
        }
        case 'check_worksheet': {
            const doc = await resolveDoc(ctx, args.path);
            const text = doc.model.getValue();
            const source = doc.tab.filePath ?? undefined;
            const [lint, run] = await Promise.all([ctx.lint(text, source), ctx.run(text, source)]);
            return withStaleNote(log, doc, checkResult(doc.tab.filePath ?? doc.tab.title, lint, run));
        }
        case 'render_worksheet': {
            const doc = await resolveDoc(ctx, args.path);
            const run = await ctx.run(doc.model.getValue(), doc.tab.filePath ?? undefined);
            return withStaleNote(log, doc, renderResult(doc.tab.filePath ?? doc.tab.title, run));
        }
        case 'open_document': {
            if (typeof args.path !== 'string' || !args.path) throw new Error('`path` is required.');
            await ctx.openFile(args.path);
            return describe(findDoc(ctx, args.path));
        }
        default:
            throw new Error(`Unknown tool ${tool}`);
    }
}
