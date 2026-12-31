import * as vscode from 'vscode';
import type { ILogger } from 'calcpad-frontend';
import * as path from 'path';
import { writeUiOverrides, stampFileInfoText, patchFileInfoText, onlyReviewChanged, applyLineEdits, s3Translator } from 'calcpad-frontend';
import type { LineEdit } from 'calcpad-frontend';
import type { CalcpadApiClient, UiEditHistory, UiOverrideStore, UiPauseStore } from 'calcpad-frontend';
import { handleFrameStateMessage } from './previewFrame';

/**
 * A `.cpdz` opened in the workbench. The decoded source is held in memory — it is
 * never surfaced as a text document — alongside the file's original bytes, which
 * `encodeCpdz` needs to keep the other entries of a composite archive on save.
 */
class CompiledWorksheetDocument implements vscode.CustomDocument {
    /** Changed since last written in place, which is what makes a save an update. */
    public dirty = false;
    /** The file was replaced under unsaved values. */
    public diverged = false;
    /** The language to ask about that in. */
    public locale?: string;
    /** The last revert; false if values entered meanwhile were kept. */
    public reverted?: Promise<boolean>;
    /** The source as last read or written, so a save that only records a review isn't an update. */
    public savedText: string;

    constructor(
        readonly uri: vscode.Uri,
        public text: string,
        public originalBytes: Uint8Array,
    ) {
        this.savedText = text;
    }

    dispose(): void { /* nothing held beyond the fields above */ }
}

/**
 * Renders `text` into `panel` — as the `#UI` input form, or as the print report of the
 * values entered into it. Supplied by the extension, which owns the conversion.
 */
type RenderPanel = (
    panel: vscode.WebviewPanel,
    text: string,
    uri: vscode.Uri,
    kind: 'form' | 'report',
) => Promise<void>;

/**
 * Opens compiled worksheets as an editor in their own right: a `.cpdz` is binary and meant to be
 * filled in rather than read, so it never becomes a `TextDocument` — the file is decoded, rendered
 * as the `#UI` input form, and the values entered into it written back by re-encoding around them
 * without exposing the source. Values mark the document dirty as content changes rather than
 * undoable edits, so `Ctrl+S` and the save prompts work normally.
 */
export class CalcpadCompiledEditorProvider
    implements vscode.CustomEditorProvider<CompiledWorksheetDocument>, vscode.Disposable {

    public static readonly viewType = 'calcpad.compiledWorksheet';
    /** The report panel's view type, which package.json's menus key their buttons off. */
    public static readonly reportViewType = 'calcpadCompiledReport';

    private readonly _onDidChange =
        new vscode.EventEmitter<vscode.CustomDocumentContentChangeEvent<CompiledWorksheetDocument>>();
    public readonly onDidChangeCustomDocument = this._onDidChange.event;

    private readonly _panels = new Map<string, Set<vscode.WebviewPanel>>();
    // Open documents by uri, so the extension's preview and export commands can reach a
    // compiled worksheet's source: it is held here and nowhere else.
    private readonly _docs = new Map<string, CompiledWorksheetDocument>();
    private readonly _reports = new Map<string, vscode.WebviewPanel>();
    private _registration: vscode.Disposable | undefined;

    /** Who and what a save stamps into the file info. */
    public fileInfoStamp?: () => { userName: string; programVersion: string };
    public onDidWrite?: (uri: vscode.Uri) => void;

    constructor(
        private readonly _apiClient: CalcpadApiClient,
        private readonly _uiOverrides: UiOverrideStore,
        private readonly _uiHistory: UiEditHistory,
        private readonly _uiPause: UiPauseStore,
        private readonly _renderPanel: RenderPanel,
        private readonly _log: ILogger,
    ) {}

    public static register(
        apiClient: CalcpadApiClient,
        uiOverrides: UiOverrideStore,
        uiHistory: UiEditHistory,
        uiPause: UiPauseStore,
        renderPanel: RenderPanel,
        log: ILogger,
    ): CalcpadCompiledEditorProvider {
        const provider = new CalcpadCompiledEditorProvider(apiClient, uiOverrides, uiHistory, uiPause, renderPanel, log);
        provider._registration = vscode.window.registerCustomEditorProvider(
            CalcpadCompiledEditorProvider.viewType,
            provider,
            { supportsMultipleEditorsPerDocument: true, webviewOptions: { retainContextWhenHidden: true } },
        );
        return provider;
    }

    dispose(): void {
        this._registration?.dispose();
        for (const report of this._reports.values()) report.dispose();
    }

    /**
     * The decoded source of an open compiled worksheet, or undefined when that file has
     * no editor open on it. Entered values are not applied here — they live in the shared
     * override store under the same uri, which the render and export paths pass along.
     */
    public sourceFor(uri: vscode.Uri): string | undefined {
        return this._docs.get(uri.toString())?.text;
    }

    public isDirty(uri: vscode.Uri): boolean {
        return !!this._docs.get(uri.toString())?.dirty;
    }

    /** Applies the Info tab's edit to an open compiled worksheet. Returns false when nothing changed. */
    public updateFileInfo(uri: vscode.Uri, patch: unknown): boolean {
        const document = this._docs.get(uri.toString());
        const text = document && patchFileInfoText(document.text, patch);
        if (!document || text == null || text === document.text) return false;
        document.text = text;
        document.dirty = true;
        this._onDidChange.fire({ document });
        return true;
    }

    /** The source as a save would write it, entered values included. */
    public textWithValues(uri: vscode.Uri): string | undefined {
        const document = this._docs.get(uri.toString());
        return document && this._withValues(document);
    }

    private _withValues(document: CompiledWorksheetDocument): string {
        const overrides = this._uiOverrides.toRecord(document.uri.toString());
        return overrides ? writeUiOverrides(document.text, overrides) : document.text;
    }

    /** Re-reads a worksheet without unsaved values from disk; false if it has some. */
    public async reload(uri: vscode.Uri): Promise<boolean> {
        const document = this._docs.get(uri.toString());
        return !document || this._load(document, () => !document.dirty);
    }

    public markDiverged(uri: vscode.Uri, locale?: string): void {
        const document = this._docs.get(uri.toString());
        if (!document?.dirty) return;
        document.diverged = true;
        document.locale = locale;
    }

    /** Applies footer edits, ids included; false when the worksheet is no longer open. */
    public applyFooterEdits(uri: vscode.Uri, edits: LineEdit[]): boolean {
        const document = this._docs.get(uri.toString());
        if (!document) return false;
        document.text = applyLineEdits(document.text, edits);
        document.dirty = true;
        this._onDidChange.fire({ document });
        return true;
    }

    /** Re-renders an open compiled worksheet's form and report. */
    public async refresh(uri: vscode.Uri): Promise<void> {
        const document = this._docs.get(uri.toString());
        if (document) await this._refresh(document);
    }

    /**
     * Opens the report for a compiled worksheet beside its form, or closes it if it is
     * already open. Together with the form it is the whole of what a `.cpdz` shows — the
     * source stays hidden — and it re-renders as values are entered.
     */
    public async toggleReport(uri: vscode.Uri): Promise<void> {
        const key = uri.toString();
        const open = this._reports.get(key);
        if (open) {
            open.dispose();
            return;
        }
        const document = this._docs.get(key);
        if (!document) return;

        const form = this.formPanel(uri);
        const panel = vscode.window.createWebviewPanel(
            CalcpadCompiledEditorProvider.reportViewType,
            `CalcpadCE Report - ${path.basename(uri.fsPath)}`,
            vscode.ViewColumn.Beside,
            // The rendered worksheet is sandboxed a frame deeper (see previewFrame.ts),
            // which the workbench's find widget cannot reach and which needs no local
            // resources — a compiled worksheet carries its images inline.
            { enableScripts: true, retainContextWhenHidden: true, localResourceRoots: [] },
        );
        this._reports.set(key, panel);
        // The report carries no controls, so the frame's own state — where it was
        // scrolled to, links clicked in it — is all it has to send.
        panel.webview.onDidReceiveMessage(message => { handleFrameStateMessage(panel, message); });
        panel.onDidDispose(() => {
            if (this._reports.get(key) === panel) this._reports.delete(key);
        });
        this._log.appendLine(`[cpdz] report opened for ${uri.fsPath}`);
        await this._renderPanel(panel, document.text, document.uri, 'report');
        // The report is there to be watched while the form is filled in, so the form
        // takes the focus back off it.
        form?.reveal(form.viewColumn, false);
    }

    /** The form a command acts on: the focused one when the worksheet is open in several. */
    public formPanel(uri: vscode.Uri): vscode.WebviewPanel | undefined {
        const forms = [...(this._panels.get(uri.toString()) ?? [])];
        return forms.find(p => p.active) ?? forms[0];
    }

    async openCustomDocument(uri: vscode.Uri): Promise<CompiledWorksheetDocument> {
        const bytes = await vscode.workspace.fs.readFile(uri);
        const decoded = await this._apiClient.decodeCpdz(bytes);
        if (!decoded) throw new Error(`Could not read the compiled worksheet ${uri.fsPath}`);
        this._log.appendLine(`[cpdz] opened ${uri.fsPath} (composite: ${decoded.composite})`);
        return new CompiledWorksheetDocument(uri, decoded.content, bytes);
    }

    async resolveCustomEditor(
        document: CompiledWorksheetDocument,
        panel: vscode.WebviewPanel,
    ): Promise<void> {
        panel.webview.options = { enableScripts: true, localResourceRoots: [] };
        this._track(document, panel);

        panel.webview.onDidReceiveMessage(message => {
            // Scroll offset, #UI position and outbound links belong to the frame the
            // worksheet renders in, and are the same for every panel that hosts one.
            if (handleFrameStateMessage(panel, message)) return;
            // The form posts every edited control and its undo/redo; anything else the preview
            // scripts send (line links, console relay) has no meaning without a text editor.
            const docKey = document.uri.toString();
            let applied: boolean;
            if (message?.type === 'uiValueChange')
                applied = this._uiHistory.set(docKey, this._uiOverrides, docKey, String(message.varName), String(message.newValue));
            else if (message?.type === 'uiUndo')
                applied = this._uiHistory.undo(docKey, this._uiOverrides, docKey);
            else if (message?.type === 'uiRedo')
                applied = this._uiHistory.redo(docKey, this._uiOverrides, docKey);
            else return;
            if (!applied) return;
            document.dirty = true;
            this._onDidChange.fire({ document });
            // Re-render so results depending on the edited value recalculate.
            void this._refresh(document);
        });

        await this._renderPanel(panel, document.text, document.uri, 'form');
    }

    async saveCustomDocument(document: CompiledWorksheetDocument): Promise<void> {
        await this._write(document, document.uri, { stamp: document.dirty });
    }

    async saveCustomDocumentAs(
        document: CompiledWorksheetDocument,
        destination: vscode.Uri,
    ): Promise<void> {
        // Saved elsewhere, the open worksheet keeps its own ids
        const inPlace = destination.toString() === document.uri.toString();
        await this._write(document, destination, { stamp: true, inPlace, newIdentity: !inPlace });
    }

    async revertCustomDocument(document: CompiledWorksheetDocument): Promise<void> {
        const before = this._withValues(document);
        document.reverted = this._load(document, () => this._withValues(document) === before);
        if (!await document.reverted) this._onDidChange.fire({ document });
    }

    /** Waits for a revert; false if it kept values entered meanwhile. */
    public async reverted(uri: vscode.Uri): Promise<boolean> {
        return await this._docs.get(uri.toString())?.reverted ?? true;
    }

    private async _load(document: CompiledWorksheetDocument, still = () => true): Promise<boolean> {
        const bytes = await vscode.workspace.fs.readFile(document.uri);
        const decoded = await this._apiClient.decodeCpdz(bytes);
        if (!decoded) throw new Error(`Could not re-read the compiled worksheet ${document.uri.fsPath}`);
        if (!still()) return false;
        document.text = decoded.content;
        document.savedText = decoded.content;
        document.originalBytes = bytes;
        document.dirty = false;
        document.diverged = false;
        // Drop the entered values so the form comes back as the file has it.
        this._uiOverrides.clear(document.uri.toString());
        this._uiHistory.clear(document.uri.toString());
        this._uiPause.clear(document.uri.toString());
        await this._refresh(document);
        return true;
    }

    async backupCustomDocument(
        document: CompiledWorksheetDocument,
        context: vscode.CustomDocumentBackupContext,
    ): Promise<vscode.CustomDocumentBackup> {
        await this._write(document, context.destination, { inPlace: false });
        return {
            id: context.destination.toString(),
            delete: async () => {
                try { await vscode.workspace.fs.delete(context.destination); } catch { /* already gone */ }
            },
        };
    }

    /**
     * Re-encodes around the entered values and writes to `target`, handing the original bytes
     * to the encoder so a composite archive keeps its bundled images. Writing in place adopts
     * the result as the document's new baseline; a backup leaves it alone, and is not a save,
     * so it stamps no file info.
     */
    private async _write(
        document: CompiledWorksheetDocument,
        target: vscode.Uri,
        { inPlace = true, stamp = false, newIdentity = false }:
            { inPlace?: boolean; stamp?: boolean; newIdentity?: boolean } = {},
    ): Promise<void> {
        if (inPlace && document.diverged) {
            const t = s3Translator(document.locale);
            const overwrite = t('Overwrite');
            const choice = await vscode.window.showWarningMessage(
                t('{name} was changed on disk. Overwrite it with your values?', { name: path.basename(target.fsPath) }),
                { modal: true }, overwrite);
            if (choice !== overwrite) throw new vscode.CancellationError();
            document.diverged = false;
        }
        let text = this._withValues(document);
        const stamper = stamp ? this.fileInfoStamp?.() : undefined;
        if (stamper) {
            const inPlaceSave = target.toString() === document.uri.toString();
            text = stampFileInfoText(text, {
                ...stamper,
                fileName: target.fsPath,
                newIdentity,
                reviewOnly: inPlaceSave && onlyReviewChanged(document.savedText, text),
            });
        }
        const bytes = await this._apiClient.encodeCpdz(text, document.originalBytes);
        if (!bytes) throw new Error(`Could not write the compiled worksheet ${target.fsPath}`);
        await vscode.workspace.fs.writeFile(target, bytes);
        if (inPlace) {
            document.text = text;
            document.savedText = text;
            document.originalBytes = bytes;
            document.dirty = false;
            this.onDidWrite?.(document.uri);
        }
        this._log.appendLine(`[cpdz] wrote ${target.fsPath}`);
    }

    private _track(document: CompiledWorksheetDocument, panel: vscode.WebviewPanel): void {
        const key = document.uri.toString();
        const panels = this._panels.get(key) ?? new Set<vscode.WebviewPanel>();
        panels.add(panel);
        this._panels.set(key, panels);
        this._docs.set(key, document);
        panel.onDidDispose(() => {
            panels.delete(panel);
            if (panels.size > 0) return;
            this._panels.delete(key);
            this._docs.delete(key);
            // The report is a view of the form's values; with the form gone it has
            // nothing left to show.
            this._reports.get(key)?.dispose();
            // Entered values only live in memory; with no view left on the document
            // there is nothing to keep them for.
            this._uiOverrides.clear(key);
            this._uiHistory.clear(key);
            this._uiPause.clear(key);
        });
    }

    private async _refresh(document: CompiledWorksheetDocument): Promise<void> {
        const key = document.uri.toString();
        for (const panel of this._panels.get(key) ?? [])
            await this._renderPanel(panel, document.text, document.uri, 'form');
        const report = this._reports.get(key);
        if (report) await this._renderPanel(report, document.text, document.uri, 'report');
    }
}
