import * as vscode from 'vscode';
import * as path from 'path';
import * as fs from 'fs';
import * as crypto from 'crypto';
import type { S3CheckoutHost } from 'calcpad-frontend';
import { parseHeadings, DEFAULT_PDF_SETTINGS, extractPlotsFromHtml, buildZip, serializeMetadataComment, serializeSettingsDirective, hasMetadataContent, computeMetadataBlock, buildSourceDefinitionResolver, findUiDirectiveBlock, serializeUiDirective, DEFAULT_PREVIEW_SIZE_MB, DEFAULT_CONSOLE_MESSAGES_PER_DOCUMENT, coerceWriteMode, coerceLogLevel, stripCpdSnippetWrapper, readFileInfo, planFileInfoEdit, sanitizeFileInfoPatch, readUiOverrides, planMetadataFooter, planUiOverridesToSource, toRangeEdits, selectionLineRange, uploadToS3, runS3Action } from 'calcpad-frontend';
import type { CalcpadApiClient, ParseMode, ExtractedPlot, MetadataCommentBlock, MetadataCommentData, MetadataLayout, SettingsValues, UiDirectiveData, UiControl, LineEdit, HotkeyBinding, CustomSnippet } from 'calcpad-frontend';
import { readCustomizations, customizationExtras, CUSTOMIZATION_KEYS, buildSettingToggle } from 'calcpad-frontend';
import { CalcpadSettingsManager } from './calcpadSettings';
import { CalcpadInsertManager } from './calcpadInsertManager';
import { VSCodeLogger } from './adapters';

export class CalcpadVueUIProvider implements vscode.WebviewViewProvider {
    public static readonly viewType = 'calcpadVueUI';

    private _view?: vscode.WebviewView;
    private _webviewReady = false;
    private _pendingInsertSearch = false;
    private _pendingPanelMessage: Record<string, unknown> | null = null;
    /** Keybindings were saved, reset or switched with a preset. */
    public onKeybindingsChanged?: () => void;
    /** Hotkeys VS Code and other extensions already bind, for the panel's conflict check. */
    public getHostHotkeys?: () => HotkeyBinding[];
    private _outputChannel: VSCodeLogger;
    private _cachedPlots: ExtractedPlot[] = [];
    private _cachedHtml: string = '';
    private _inputMode = false;
    private _sourceless = false;
    /**
     * Extension supplies a getter that combines `activeTextEditor` with the
     * remembered preview-source editor so plot fetching still works when the
     * preview panel is focused (which nulls out `activeTextEditor`).
     */
    public getSourceEditor?: () => vscode.TextEditor | undefined;
    public onPreviewThemeChanged?: () => void | Promise<void>;
    public onSettingsChanged?: () => void | Promise<void>;
    public onLogLevelChanged?: (level: string) => void;
    public onAutoRunChanged?: () => void;
    /**
     * Renders the active document as an input form and reports the controls it produced,
     * or null when it could not be rendered. The extension owns the api client and the
     * per-document cache, so the panel asks rather than renders.
     */
    public resolveUiControls?: () => Promise<UiControl[] | null>;
    /** Entered #UI values the panel rewrote, so the extension's in-memory ones follow. */
    public onUiOverridesEdited?: (documentUri: string, overrides: Record<string, string>) => void;
    public onShowFileMetadataChanged?: () => void;
    public onUiOverrideHintsChanged?: () => void;
    /** The compiled worksheet being worked in, which has no text editor for the Properties tab to read. */
    public getCompiledSource?: () => { uri: vscode.Uri; text: string } | undefined;
    public updateCompiledFileInfo?: (uri: vscode.Uri, patch: unknown) => void;
    /** Saves a compiled worksheet with unsaved changes; false when it couldn't be saved. */
    public saveCompiled?: (uri: vscode.Uri) => Promise<boolean>;
    /** The local server's client, which the S3 tab's requests go through. */
    public getApiClient?: () => CalcpadApiClient | undefined;
    public getS3Host?: (locale: string | undefined) => S3CheckoutHost;
    private readonly _draftDocs = new Set<string>();
    public getCompiledText?: (uri: vscode.Uri) => string | undefined;
    /** A compiled worksheet as a save would write it, entered values included. */
    public getCompiledUploadText?: (uri: vscode.Uri) => string | undefined;
    public editCompiledSource?: (uri: vscode.Uri, edits: LineEdit[]) => boolean;
    public programVersion = '';

    /** Parse mode at a document line. Set by the extension, so the server cache is used first. */
    public getParseMode?: (document: vscode.TextDocument, line: number) => ParseMode;

    constructor(
        private readonly _extensionUri: vscode.Uri,
        private readonly _context: vscode.ExtensionContext,
        private readonly _settingsManager: CalcpadSettingsManager,
        private readonly _insertManager: CalcpadInsertManager
    ) {
        this._outputChannel = new VSCodeLogger(vscode.window.createOutputChannel('CalcpadCE Vue'));
        this._outputChannel.appendLine('CalcPad Vue UI Provider initialized', 'verbose');

        // Register callback to refresh UI when snippets are loaded from server
        this._insertManager.onSnippetsLoaded(() => {
            this._outputChannel.appendLine('Snippets loaded - refreshing Vue UI', 'verbose');
            this._sendInitialData();
        });
    }

    public resolveWebviewView(
        webviewView: vscode.WebviewView,
        context: vscode.WebviewViewResolveContext,
        _token: vscode.CancellationToken,
    ) {
        this._view = webviewView;
        this._webviewReady = false;
        this._draftDocs.clear();
        // A hidden view loses its content, and the unapplied forms with it
        webviewView.onDidChangeVisibility(() => {
            if (webviewView.visible) return;
            this._webviewReady = false;
            this._draftDocs.clear();
        });
        webviewView.onDidDispose(() => {
            this._view = undefined;
            this._webviewReady = false;
            this._draftDocs.clear();
        });
        this._outputChannel.appendLine('Resolving Vue webview view', 'verbose');

        webviewView.webview.options = {
            // Allow scripts in the webview
            enableScripts: true,
            localResourceRoots: [
                this._extensionUri
            ]
        };

        webviewView.webview.html = this._getHtmlForWebview(webviewView.webview);
        this._outputChannel.appendLine('Webview HTML set', 'verbose');

        // Handle messages from the webview
        webviewView.webview.onDidReceiveMessage(data => this._onMessage(data));

        // Send initial data
        this._sendInitialData();
        this._postInputMode();

        // Refresh headings when the user switches editor tabs
        vscode.window.onDidChangeActiveTextEditor(() => {
            this._sendHeadings();
        });

        // Debounced refresh of headings when the document content changes
        let tocTimer: ReturnType<typeof setTimeout> | undefined;
        vscode.workspace.onDidChangeTextDocument((e) => {
            const editor = this.getSourceEditor?.() ?? vscode.window.activeTextEditor;
            if (editor && e.document === editor.document) {
                if (tocTimer) clearTimeout(tocTimer);
                tocTimer = setTimeout(() => this._sendHeadings(), 800);
            }
        });
    }

    /** Handles a panel message; also runs hotkey toggles while the panel isn't open. */
    private async _onMessage(data: any): Promise<void> {
        const webview = this._view?.webview ?? { postMessage: async (_message: unknown) => false };
        this._outputChannel.appendLine(`Received message: ${data.type}`, 'verbose');
        switch (data.type) {
            case 'insertText': {
                const insertEditor = this.getSourceEditor?.() ?? vscode.window.activeTextEditor;
                if (insertEditor) {
                    const position = insertEditor.selection.active;
                    // Markup snippets are written for Calcpad mode; an #html/#markdown
                    // block takes the same content unwrapped and unquoted.
                    const mode = this.getParseMode?.(insertEditor.document, position.line) ?? 'cpd';
                    const text = mode === 'cpd' ? data.text : stripCpdSnippetWrapper(data.text);
                    await insertEditor.edit(editBuilder => {
                        editBuilder.insert(position, text);
                    });
                    await vscode.window.showTextDocument(insertEditor.document, insertEditor.viewColumn);
                }
                break;
            }

            case 'insertImage':
                vscode.commands.executeCommand('vscode-calcpad.insertImage');
                break;

            case 'getSettings':
                await this._settingsManager.ready;
                webview.postMessage(await this._buildSettingsResponse());
                break;

            case 'updateSettings':
                this._settingsManager.updateSettings(data.settings);
                void this.onSettingsChanged?.();
                break;

            case 'resetSettings':
                await this._settingsManager.resetSettings();
                webview.postMessage({
                    type: 'settingsReset',
                    settings: this._settingsManager.getSettings(),
                });
                webview.postMessage(await this._buildSettingsResponse());
                this.onKeybindingsChanged?.();
                break;

            case 'updateCustomizations': {
                const source = (data.customizations ?? {}) as Record<string, unknown>;
                const next = readCustomizations(key => source[key] === undefined ? undefined : JSON.stringify(source[key]));
                const extras = customizationExtras(next);
                for (const key of CUSTOMIZATION_KEYS) {
                    if (this._settingsManager.getExtra(key) !== extras[key]) this._settingsManager.setExtra(key, extras[key]);
                }
                this.onKeybindingsChanged?.();
                break;
            }

            case 'saveNamedConfig': {
                const result = await this._settingsManager.savePreset(data.name);
                if (!result.ok) {
                    webview.postMessage({
                        type: 'saveNamedConfigError',
                        message: result.message,
                    });
                } else {
                    webview.postMessage(await this._buildSettingsResponse());
                }
                break;
            }

            case 'showAlert': {
                const text = String(data.message ?? '');
                if (data.kind === 'error') { void vscode.window.showErrorMessage(text); }
                else if (data.kind === 'warning') { void vscode.window.showWarningMessage(text); }
                else { void vscode.window.showInformationMessage(text); }
                break;
            }

            case 'switchConfig':
                await this._settingsManager.loadPreset(data.name);
                webview.postMessage(await this._buildSettingsResponse());
                this.onKeybindingsChanged?.();
                break;

            case 'openSettingsFolder':
                await this._settingsManager.openSettingsFolder();
                break;

            case 'updatePreviewTheme':
                this._settingsManager.setExtra('previewTheme', data.theme);
                void this.onPreviewThemeChanged?.();
                break;

            case 'updateColorTheme':
                await vscode.workspace.getConfiguration('workbench').update('colorTheme', data.theme, vscode.ConfigurationTarget.Global);
                break;

            case 'updateCommentFormat':
                this._settingsManager.setExtra('commentFormat', data.format);
                break;

            case 'updateFormattingHotkeys':
                this._settingsManager.setExtra('formattingHotkeys', data.enabled);
                break;

            case 'updateQuickTyping':
                this._settingsManager.setExtra('quickTyping', data.enabled);
                break;

            case 'updatePreviewCursorSync':
                this._settingsManager.setExtra('previewCursorSync', data.enabled);
                break;

            case 'updateAutoRun':
                this._settingsManager.setExtra('autoRun', data.enabled);
                this.onAutoRunChanged?.();
                break;

            case 'updateAutoInputMode':
                this._settingsManager.setExtra('autoInputMode', data.enabled);
                break;

            case 'updateShowFileMetadata':
                this._settingsManager.setExtra('showFileMetadata', !!data.enabled);
                this.onShowFileMetadataChanged?.();
                break;

            case 'updateShowUiOverrideHints':
                this._settingsManager.setExtra('uiOverrideHints', !!data.enabled);
                this.onUiOverrideHintsChanged?.();
                break;

            case 'updateAutoSyncUiValues':
                this._settingsManager.setExtra('autoSyncUiValues', !!data.enabled);
                break;

            // Changes what an open preview renders, so it is re-run rather than
            // left showing the values the previous setting asked for.
            case 'updatePreviewUiOverrides':
                this._settingsManager.setExtra('previewUiOverrides', data.enabled);
                void this.onSettingsChanged?.();
                break;

            case 'updatePreviewPdf':
                this._settingsManager.setExtra('previewPdf', !!data.enabled);
                void this.onSettingsChanged?.();
                break;

            case 'updateDarkBackground':
                this._settingsManager.setExtra('darkBackground', data.color);
                break;

            case 'updateLinterMinSeverity':
                this._settingsManager.setExtra('linterMinSeverity', data.severity);
                break;

            case 'updateLogLevel':
                this._settingsManager.setExtra('logLevel', data.level);
                this.onLogLevelChanged?.(data.level);
                break;

            case 'updateWriteMode':
                this._settingsManager.setExtra('writeMode', coerceWriteMode(data.mode));
                break;

            case 'writeFilesNow':
                vscode.commands.executeCommand('vscode-calcpad.writeDataFiles');
                break;

            // Decides whether an open preview is shown at all, so raising it has to
            // re-render — a document blocked under the old value is showing the notice
            // rather than a render, and nothing else would replace it.
            case 'updateMaxPreviewSize':
                this._settingsManager.setExtra('maxPreviewSizeMB', data.value);
                void this.onSettingsChanged?.();
                break;

            // Baked into the scripts a render injects, so it only takes effect on the
            // next one.
            case 'updateMaxPreviewConsoleMessages':
                this._settingsManager.setExtra('maxPreviewConsoleMessages', data.value);
                void this.onSettingsChanged?.();
                break;

            case 'updatePdfSettings': {
                const current = this._settingsManager.getExtraObject<Record<string, unknown>>('pdfSettings', {});
                this._settingsManager.setExtra('pdfSettings', { ...current, ...data.settings });
                break;
            }

            case 'resetPdfSettings': {
                this._settingsManager.setExtra('pdfSettings', {});
                const resetPdfSettings = { ...DEFAULT_PDF_SETTINGS };
                webview.postMessage({
                    type: 'pdfSettingsReset',
                    settings: resetPdfSettings,
                });
                break;
            }

            case 'openLogsFolder': {
                // Resolve the same logs directory the server manager uses.
                // Folder may not exist yet on a fresh install — create it so the
                // OS file explorer has something to open instead of erroring.
                const logsDir = path.join(this._context.extensionPath, 'bin', 'logs');
                try { fs.mkdirSync(logsDir, { recursive: true }); } catch { /* best-effort */ }
                try {
                    await vscode.env.openExternal(vscode.Uri.file(logsDir));
                    this._outputChannel.appendLine(`Opened logs folder: ${logsDir}`, 'verbose');
                } catch (err) {
                    const msg = err instanceof Error ? err.message : String(err);
                    this._outputChannel.appendLine(`Failed to open logs folder: ${msg}`, 'warning');
                    vscode.window.showErrorMessage(`Could not open logs folder: ${msg}`);
                }
                break;
            }

            case 'getPdfSettings': {
                const stored = this._settingsManager.getExtraObject<Partial<typeof DEFAULT_PDF_SETTINGS>>('pdfSettings', {});
                const pdfSettings = { ...DEFAULT_PDF_SETTINGS, ...stored };
                webview.postMessage({
                    type: 'pdfSettingsResponse',
                    settings: pdfSettings,
                });
                break;
            }

            // The Export tab names which rendering it wants; the PDF tab's Generate
            // button sends none, and the commands default to the report.
            case 'generatePdf':
                vscode.commands.executeCommand('vscode-calcpad.printToPdf', data.variant);
                break;

            case 'saveSourceHtml':
                vscode.commands.executeCommand('vscode-calcpad.saveSourceHtml', data.variant);
                break;

            case 'saveDocx':
                vscode.commands.executeCommand('vscode-calcpad.saveDocx', data.variant);
                break;

            case 'saveCompiled':
                vscode.commands.executeCommand('vscode-calcpad.saveAsCompiled');
                break;

            case 'savePortable':
                vscode.commands.executeCommand('vscode-calcpad.exportPortable');
                break;

            case 'getPlots':
                await this._handleGetPlots();
                break;

            case 'savePlot':
                await this._handleSavePlot(data.index);
                break;

            case 'savePlotsZip':
                await this._handleSavePlotsZip();
                break;

            case 'getInsertData':
                this._webviewReady = true;
                if (this._pendingInsertSearch) this.focusInsertSearch();
                this._flushPendingPanelMessage();
                this._sendInitialData();
                break;

            case 'getVariables':
                // Trigger a refresh of variables from the current document
                const editor = this.getSourceEditor?.() ?? vscode.window.activeTextEditor;
                if (editor && (editor.document.languageId === 'calcpad' || editor.document.languageId === 'plaintext')) {
                    vscode.commands.executeCommand('calcpad.refreshVariables');
                }
                break;

            case 'getHeadings':
                {
                    const headingsEditor = this.getSourceEditor?.() ?? vscode.window.activeTextEditor;
                    if (headingsEditor && (headingsEditor.document.languageId === 'calcpad' || headingsEditor.document.languageId === 'plaintext')) {
                        const text = headingsEditor.document.getText();
                        const headings = parseHeadings(text);
                        webview.postMessage({
                            type: 'updateHeadings',
                            headings
                        });
                    } else {
                        webview.postMessage({
                            type: 'updateHeadings',
                            headings: []
                        });
                    }
                }
                break;

            // While a worksheet is being filled in, the panel the user is working in is
            // the input form, not the source editor, and a focused webview leaves
            // `activeTextEditor` undefined. So the rendered views are scrolled too, and
            // the cursor moves without pulling focus off the form.
            case 'goToLine':
                {
                    const goToEditor = this.getSourceEditor?.() ?? vscode.window.activeTextEditor;
                    if (typeof data.line !== 'number') break;
                    if (goToEditor) {
                        const lineIndex = Math.min(Math.max(0, data.line - 1), goToEditor.document.lineCount - 1);
                        const lineEnd = goToEditor.document.lineAt(lineIndex).range.end;
                        goToEditor.selection = new vscode.Selection(lineEnd, lineEnd);
                        goToEditor.revealRange(goToEditor.document.lineAt(lineIndex).range, vscode.TextEditorRevealType.InCenter);
                        if (!this._inputMode) {
                            vscode.window.showTextDocument(goToEditor.document, goToEditor.viewColumn);
                        }
                    }
                    if (this._inputMode) {
                        vscode.commands.executeCommand('vscode-calcpad.focusPreviewToLine', data.line);
                    }
                }
                break;

            case 'refreshDocument':
                this._outputChannel.appendLine('[Vue UI] Run preview requested', 'verbose');
                vscode.commands.executeCommand('calcpad.runPreview');
                break;

            case 'prettifyDocument':
                this._outputChannel.appendLine('[Vue UI] Prettify document requested', 'verbose');
                vscode.commands.executeCommand('vscode-calcpad.prettifyDocument');
                break;

            case 'getPrettifySettings': {
                webview.postMessage({
                    type: 'prettifySettingsResponse',
                    indentStyle: this._settingsManager.getExtra('prettifyIndentStyle', 'tab'),
                    indentSize: this._settingsManager.getExtraNumber('prettifyIndentSize', 4),
                    trimTrailingWhitespace: this._settingsManager.getExtraBool('prettifyTrimTrailingWhitespace', true),
                });
                break;
            }

            case 'updatePrettifyIndentStyle':
                this._settingsManager.setExtra('prettifyIndentStyle', data.value);
                break;

            case 'updatePrettifyIndentSize':
                this._settingsManager.setExtra('prettifyIndentSize', data.value);
                break;

            case 'updatePrettifyTrim':
                this._settingsManager.setExtra('prettifyTrimTrailingWhitespace', data.value);
                break;

            case 'getMetadataContext':
                this.updateMetadataContext(this._computeMetadataBlock(), this._metadataEditor());
                break;

            case 'updateMetadata':
                await this._handleUpdateMetadata(data);
                break;

            case 'getDocumentMetadata':
                this.refreshDocumentMetadata();
                break;

            case 'updateFileInfo':
                await this._handleUpdateFileInfo(data.patch);
                break;

            case 'updateUiOverrides':
                await this._handleUpdateUiOverrides(data.overrides);
                break;

            case 'overrideUiDefaults':
                await this._overrideUiDefaults(data.keys);
                break;

            case 'markFileReviewed':
                await this._markFileReviewed();
                break;

            case 'updateUserName':
                this._settingsManager.setExtra('userName', String(data.value ?? '').trim());
                break;

            case 's3Action':
                await this._handleS3Action(data);
                break;
            case 'metadataDraftDirty':
                if (data.dirty) this._draftDocs.add(`${data.docKey} ${data.form}`);
                else this._draftDocs.delete(`${data.docKey} ${data.form}`);
                break;
            case 'updateS3Url':
                this._settingsManager.setExtra('s3Url', String(data.value ?? '').trim());
                break;

            case 's3Request':
                await this._handleS3Request(data);
                break;

            case 's3Upload':
                await this._handleS3Upload(data);
                break;

            case 'getUiControls':
                {
                    // A failed render leaves the panel unresolved rather than empty:
                    // "no controls" and "could not tell" must not read the same to a
                    // purge button.
                    const controls = await this.resolveUiControls?.();
                    if (controls) this.updateUiControls(controls);
                }
                break;

            case 'debug':
                this._outputChannel.appendLine(`[Vue Debug] ${data.message}`, 'verbose');
                break;
        }
    }

    private _getInstalledThemes(): Array<{ label: string; id: string; kind: 'dark' | 'light' }> {
        const themes: Array<{ label: string; id: string; kind: 'dark' | 'light' }> = [];
        for (const ext of vscode.extensions.all) {
            const contributed = ext.packageJSON?.contributes?.themes;
            if (!Array.isArray(contributed)) continue;
            for (const t of contributed) {
                if (!t?.label) continue;
                const uiTheme: string = t.uiTheme ?? 'vs-dark';
                const kind: 'dark' | 'light' = uiTheme === 'vs' || uiTheme === 'hc-light' ? 'light' : 'dark';
                themes.push({ label: t.label, id: t.id ?? t.label, kind });
            }
        }
        themes.sort((a, b) => a.label.localeCompare(b.label));
        return themes;
    }

    private async _sendInitialData() {
        if (!this._view) return;

        // Ensure snippets are loaded
        if (!this._insertManager.isLoaded()) {
            try {
                await this._insertManager.loadSnippets();
            } catch (error) {
                this._outputChannel.appendLine('[Vue UI] Failed to load snippets: ' + error, 'warning');
            }
        }

        // Send insert items as flat array
        const insertItems = this._insertManager.getAllItems();
        this._outputChannel.appendLine('Sending ' + insertItems.length + ' insert items', 'verbose');
        this._view.webview.postMessage({
            type: 'insertDataResponse',
            items: insertItems
        });
    }

    /**
     * Build the payload used by `settingsResponse` messages. Single source of
     * truth for the getSettings/resetSettings/saveNamedConfig/switchConfig
     * handlers so their payloads can't drift out of sync.
     */
    private async _buildSettingsResponse(): Promise<Record<string, unknown>> {
        const sm = this._settingsManager;
        return {
            type: 'settingsResponse',
            settings: sm.getSettings(),
            previewTheme: sm.getExtra('previewTheme', 'system'),
            colorTheme: vscode.workspace.getConfiguration('workbench').get<string>('colorTheme', ''),
            availableThemes: this._getInstalledThemes(),
            commentFormat: sm.getExtra('commentFormat', 'auto'),
            enableFormattingHotkeys: sm.getExtraBool('formattingHotkeys', true),
            enableQuickTyping: sm.getExtraBool('quickTyping', true),
            enablePreviewCursorSync: sm.getExtraBool('previewCursorSync', false),
            enableAutoRun: sm.getExtraBool('autoRun', true),
            enableAutoInputMode: sm.getExtraBool('autoInputMode', true),
            enablePreviewUiOverrides: sm.getExtraBool('previewUiOverrides', false),
            enablePreviewPdf: sm.getExtraBool('previewPdf', false),
            showFileMetadata: sm.getExtraBool('showFileMetadata', false),
            showUiOverrideHints: sm.getExtraBool('uiOverrideHints', false),
            autoSyncUiValues: sm.getExtraBool('autoSyncUiValues', false),
            darkBackground: sm.getExtra('darkBackground', '#1e1e1e'),
            linterMinSeverity: sm.getExtra('linterMinSeverity', 'information'),
            logLevel: coerceLogLevel(sm.getExtra('logLevel', 'warning')),
            writeMode: sm.getWriteMode(),
            maxPreviewSizeMB: sm.getExtraNumber('maxPreviewSizeMB', DEFAULT_PREVIEW_SIZE_MB),
            maxPreviewConsoleMessages: sm.getExtraNumber(
                'maxPreviewConsoleMessages', DEFAULT_CONSOLE_MESSAGES_PER_DOCUMENT),
            userName: sm.getExtra('userName', ''),
            s3Url: sm.getExtra('s3Url', ''),
            activeConfig: sm.getActivePresetName(),
            availableConfigs: await sm.listPresets(),
            customizations: readCustomizations(key => sm.getExtra(key)),
            hostHotkeys: this.getHostHotkeys?.() ?? [],
        };
    }

    /** A setting hotkey: toggles a boolean setting, or opens the setting in the panel. */
    public async runSettingHotkey(id: string): Promise<void> {
        const sm = this._settingsManager;
        const toggle = buildSettingToggle(id, {
            getExtra: key => sm.getExtras()[key],
            settings: sm.getSettings(),
            pdfSettings: { ...DEFAULT_PDF_SETTINGS, ...sm.getExtraObject<Partial<typeof DEFAULT_PDF_SETTINGS>>('pdfSettings', {}) },
        });
        if (!toggle) {
            await this._sendToPanel({ type: 'openSetting', id });
            return;
        }
        await this._onMessage(toggle.message);
        if (this._view) {
            if (toggle.message.type === 'updatePdfSettings') await this._onMessage({ type: 'getPdfSettings' });
            else void this._view.webview.postMessage(await this._buildSettingsResponse());
        }
        vscode.window.setStatusBarMessage(`CalcpadCE: ${toggle.label} ${toggle.enabled ? 'on' : 'off'}`, 3000);
    }

    /** Opens the Insert tab's snippet editor filled in with a draft. */
    public async openSnippetDraft(snippet: Omit<CustomSnippet, 'id'>): Promise<void> {
        await this._sendToPanel({ type: 'openSnippetDraft', snippet });
    }

    /** Shows the panel and posts a message once it is ready. */
    private async _sendToPanel(message: Record<string, unknown>): Promise<void> {
        this._pendingPanelMessage = message;
        this._view?.show(false);
        if (!this._view) await vscode.commands.executeCommand(`${CalcpadVueUIProvider.viewType}.focus`);
        this._flushPendingPanelMessage();
    }

    private _flushPendingPanelMessage(): void {
        if (!this._pendingPanelMessage || !this._webviewReady || !this._view) return;
        void this._view.webview.postMessage(this._pendingPanelMessage);
        this._pendingPanelMessage = null;
    }

    public setCachedHtml(html: string): void {
        this._cachedHtml = html;
        this._cachedPlots = extractPlotsFromHtml(html);
        if (this._view) {
            this._view.webview.postMessage({
                type: 'plotsResponse',
                plots: this._cachedPlots.map(p => ({
                    index: p.index,
                    ext: p.ext,
                    dataUri: p.dataUri,
                    sizeBytes: p.bytes.length,
                })),
            });
        }
    }

    private async _handleGetPlots(): Promise<void> {
        if (!this._view) return;
        if (this._cachedHtml) {
            this._cachedPlots = extractPlotsFromHtml(this._cachedHtml);
        } else {
            this._cachedPlots = [];
        }
        this._view.webview.postMessage({
            type: 'plotsResponse',
            plots: this._cachedPlots.map(p => ({
                index: p.index,
                ext: p.ext,
                dataUri: p.dataUri,
                sizeBytes: p.bytes.length,
            })),
        });
    }

    private async _handleSavePlot(index: number): Promise<void> {
        const plot = this._cachedPlots[index];
        if (!plot) return;
        const defaultName = `plot-${index + 1}.${plot.ext}`;
        const defaultDir = this._defaultSaveDir();
        const saveUri = await vscode.window.showSaveDialog({
            defaultUri: vscode.Uri.file(path.join(defaultDir, defaultName)),
            filters: { [plot.ext.toUpperCase()]: [plot.ext] },
        });
        if (!saveUri) return;
        await vscode.workspace.fs.writeFile(saveUri, plot.bytes);
    }

    private async _handleSavePlotsZip(): Promise<void> {
        if (this._cachedPlots.length === 0) return;
        const zipBytes = buildZip(
            this._cachedPlots.map(p => ({
                name: `plot-${p.index + 1}.${p.ext}`,
                bytes: p.bytes,
            })),
        );
        const defaultDir = this._defaultSaveDir();
        const saveUri = await vscode.window.showSaveDialog({
            defaultUri: vscode.Uri.file(path.join(defaultDir, 'calcpad-plots.zip')),
            filters: { 'ZIP Archive': ['zip'] },
        });
        if (!saveUri) return;
        await vscode.workspace.fs.writeFile(saveUri, zipBytes);
    }

    private _defaultSaveDir(): string {
        const editor = this.getSourceEditor?.() ?? vscode.window.activeTextEditor;
        if (editor && !editor.document.isUntitled) {
            return path.dirname(editor.document.uri.fsPath);
        }
        const folder = vscode.workspace.workspaceFolders?.[0]?.uri.fsPath;
        return folder ?? '';
    }

    private _sendHeadings() {
        if (!this._view) return;

        const editor = this.getSourceEditor?.() ?? vscode.window.activeTextEditor;
        if (editor && (editor.document.languageId === 'calcpad' || editor.document.languageId === 'plaintext')) {
            const headings = parseHeadings(editor.document.getText());
            this._view.webview.postMessage({ type: 'updateHeadings', headings });
        } else {
            this._view.webview.postMessage({ type: 'updateHeadings', headings: [] });
        }
    }

    public updateVariables(data: { macros: any[], variables: any[], functions: any[], customUnits: any[] }) {
        if (this._view) {
            this._outputChannel.appendLine(`Updating variables: ${data.macros.length} macros, ${data.variables.length} variables, ${data.functions.length} functions, ${data.customUnits.length} custom units`, 'verbose');
            this._view.webview.postMessage({
                type: 'updateVariables',
                data: data
            });
        }
    }

    /** Report the outcome of a "Write to Disk" run to the Export tab. */
    public writeFilesResult(ok: boolean, message: string) {
        this._view?.webview.postMessage({ type: 'writeFilesResult', ok, message });
    }

    /** Push the metadata comment (or null) the cursor currently sits in, and the selected lines, to the panel. */
    public updateMetadataContext(block: MetadataCommentBlock | null, editor?: vscode.TextEditor) {
        const sel = editor?.selection;
        const selection = sel ? selectionLineRange(sel.start.line + 1, sel.end.line + 1, sel.end.character + 1) : null;
        this._view?.webview.postMessage({ type: 'metadataContext', block, selection });
    }

    /** Push the source editor's file info and saved #UI values to the Properties tab. */
    public refreshDocumentMetadata() {
        const compiled = this.getCompiledSource?.();
        const document = compiled ? undefined : this._calcpadSourceEditor()?.document;
        const text = compiled?.text ?? document?.getText();
        this._view?.webview.postMessage({
            type: 'documentMetadata',
            info: text !== undefined ? readFileInfo(text.split(/\r?\n/)) : null,
            uiOverrides: text !== undefined ? readUiOverrides(text) ?? {} : {},
            hasDocument: text !== undefined,
            docKey: (compiled?.uri ?? document?.uri)?.toString() ?? '',
        });
    }

    private _calcpadSourceEditor(): vscode.TextEditor | undefined {
        const editor = this.getSourceEditor?.() ?? vscode.window.activeTextEditor;
        return editor && (editor.document.languageId === 'calcpad' || editor.document.languageId === 'plaintext')
            ? editor
            : undefined;
    }

    private _rangeEdits(document: vscode.TextDocument, edits: LineEdit[]) {
        const eol = document.eol === vscode.EndOfLine.CRLF ? '\r\n' : '\n';
        return toRangeEdits(edits, document.lineCount, i => document.lineAt(i).text.length, eol);
    }

    private async _applyFooterEdits(editor: vscode.TextEditor, edits: LineEdit[]): Promise<void> {
        if (!edits.length) return;
        const ranges = this._rangeEdits(editor.document, edits);
        await editor.edit(editBuilder => {
            for (const r of ranges)
                editBuilder.replace(new vscode.Range(r.startLine, r.startCharacter, r.endLine, r.endCharacter), r.text);
        });
    }

    /** Writes the Properties tab's saved #UI values into the footer, and hands them to the in-memory store. */
    private async _handleUpdateUiOverrides(raw: unknown): Promise<void> {
        const editor = this.getCompiledSource?.() ? undefined : this._calcpadSourceEditor();
        if (!editor || !raw || typeof raw !== 'object' || Array.isArray(raw)) return;
        const overrides = Object.fromEntries(Object.entries(raw).map(([k, v]) => [k, String(v)]));
        await this._applyFooterEdits(editor, planMetadataFooter(editor.document.getText().split(/\r?\n/), { uiOverrides: overrides }));
        this.onUiOverridesEdited?.(editor.document.uri.toString(), overrides);
        this.refreshDocumentMetadata();
    }

    private _postS3Response(id: unknown, status: number, data: unknown) {
        this._view?.webview.postMessage({ type: 's3Response', id, status, data });
    }

    private async _handleS3Request(data: { id: unknown; method?: string; path?: string; body?: unknown }): Promise<void> {
        const method = String(data.method ?? '').toUpperCase();
        const client = this.getApiClient?.();
        if (!client || !['GET', 'POST', 'PUT', 'DELETE'].includes(method)) {
            this._postS3Response(data.id, 0, { error: 'No CalcpadCE server is available.' });
            return;
        }
        const reply = await client.s3Request(method, String(data.path ?? ''), data.body);
        this._postS3Response(data.id, reply.status, reply.data);
    }

    /** True when the panel holds a form for this document that was not applied. */
    public hasMetadataDraft(docKey: string): boolean {
        return [...this._draftDocs].some(entry => entry.startsWith(`${docKey} `));
    }

    private async _handleS3Action(data: any): Promise<void> {
        const host = this.getS3Host?.(data.locale);
        if (!host) return;
        const reply = await runS3Action(host, data,
            waiting => void this._view?.webview.postMessage({ type: 's3Waiting', id: data.id, waiting }));
        this._postS3Response(data.id, reply.status, reply.data);
    }

    /** Uploads the active document or compiled worksheet, then stamps its footer with the new version. */
    private async _handleS3Upload(data: { id: unknown; bucket?: string; key?: string; replace?: string; module?: boolean }): Promise<void> {
        const client = this.getApiClient?.();
        const compiled = this.getCompiledSource?.();
        const document = compiled ? undefined : this._calcpadSourceEditor()?.document;
        const content = compiled ? this.getCompiledUploadText?.(compiled.uri) : document?.getText();
        if (!client || content === undefined) {
            this._postS3Response(data.id, 0, { error: client ? 'No document is open.' : 'No CalcpadCE server is available.' });
            return;
        }
        const sourceFilePath = compiled ? compiled.uri.fsPath
            : document!.isUntitled ? undefined : document!.uri.fsPath;
        const key = String(data.key ?? '');
        const reply = await uploadToS3(
            request => client.s3Request('POST', 'upload', request),
            { bucket: String(data.bucket ?? ''), key, content, sourceFilePath, replace: data.replace, module: data.module },
            {
                userName: this._settingsManager.getExtra('userName', ''),
                programVersion: this.programVersion,
                fileName: sourceFilePath ?? key,
            },
            compiled
                ? {
                    text: () => this.getCompiledText?.(compiled.uri) ?? null,
                    apply: edits => this.editCompiledSource?.(compiled.uri, edits) ?? false,
                }
                : {
                    text: () => document!.isClosed ? null : document!.getText(),
                    // TextEditor.edit fails once the editor is hidden.
                    apply: edits => {
                        const change = new vscode.WorkspaceEdit();
                        for (const r of this._rangeEdits(document!, edits))
                            change.replace(document!.uri, new vscode.Range(r.startLine, r.startCharacter, r.endLine, r.endCharacter), r.text);
                        return vscode.workspace.applyEdit(change);
                    },
                },
        );
        this.refreshDocumentMetadata();
        this._postS3Response(data.id, reply.status, reply.data);
        // The S3 tab may no longer be open to show this.
        if ((reply.data as { stamped?: boolean } | null)?.stamped === false) {
            void vscode.window.showWarningMessage(
                `Uploaded ${key}, but its new ID and version could not be written to the file.`);
        }
    }

    /** Moves saved values of plain `#UI` lines into the source; the controls are rendered afresh to match the text. */
    private async _overrideUiDefaults(raw: unknown): Promise<void> {
        const editor = this.getCompiledSource?.() ? undefined : this._calcpadSourceEditor();
        if (!editor || !Array.isArray(raw)) return;
        const document = editor.document;
        const version = document.version;
        const controls = await this.resolveUiControls?.();
        const saved = readUiOverrides(document.getText());
        if (!controls || !saved || document.version !== version) return;
        this.updateUiControls(controls);
        const plan = planUiOverridesToSource(document.getText().split(/\r?\n/), saved, controls, raw.map(String));
        if (!plan.removed.length) return;
        await this._applyFooterEdits(editor, plan.edits);
        this.onUiOverridesEdited?.(document.uri.toString(), readUiOverrides(document.getText()) ?? {});
        this.refreshDocumentMetadata();
    }

    /** Applies the Properties tab's file-info edit; a document without one has nothing to edit yet. */
    private async _handleUpdateFileInfo(patch: unknown): Promise<void> {
        const compiled = this.getCompiledSource?.();
        if (compiled) {
            this.updateCompiledFileInfo?.(compiled.uri, patch);
            this.refreshDocumentMetadata();
            return;
        }
        const editor = this._calcpadSourceEditor();
        if (!editor) return;
        const document = editor.document;
        const lines = document.getText().split(/\r?\n/);
        const current = readFileInfo(lines);
        if (!current) return;

        await this._applyFooterEdits(editor, planFileInfoEdit(lines, { ...current, ...sanitizeFileInfoPatch(patch) }));
        this.refreshDocumentMetadata();
    }

    /**
     * Records the user as reviewer and saves. Pending edits are saved first, so the review
     * is dated after them and its own save, changing nothing else, leaves last-updated alone.
     */
    private async _markFileReviewed(): Promise<void> {
        const userName = this._settingsManager.getExtra('userName', '');
        if (!userName) return;
        const review = () => ({ reviewedBy: userName, reviewedAt: new Date().toISOString() });

        const compiled = this.getCompiledSource?.();
        if (compiled) {
            if (!await this.saveCompiled?.(compiled.uri)) return;
            this.updateCompiledFileInfo?.(compiled.uri, review());
            await this.saveCompiled?.(compiled.uri);
            this.refreshDocumentMetadata();
            return;
        }

        const document = this._calcpadSourceEditor()?.document;
        if (!document) return;
        if (document.isDirty && !await document.save()) return;
        await this._handleUpdateFileInfo(review());
        await document.save();
        this.refreshDocumentMetadata();
    }

    /** Tell the panel to drop a document's unapplied Properties form. */
    public discardMetadataDraft(docKey: string) {
        for (const entry of this._draftDocs) if (entry.startsWith(`${docKey} `)) this._draftDocs.delete(entry);
        this._view?.webview.postMessage({ type: 'metadataDraftDiscard', docKey });
    }

    /**
     * Push the `#UI` controls of the active document's last input-form render. Null means
     * it has never been rendered as one, which is what makes the Properties tab withhold
     * its used/unused verdicts rather than declare every saved value orphaned.
     */
    public updateUiControls(controls: UiControl[] | null) {
        this._view?.webview.postMessage({ type: 'uiControls', controls });
    }

    private _metadataEditor(): vscode.TextEditor | undefined {
        const editor = this.getSourceEditor?.() ?? vscode.window.activeTextEditor;
        const lang = editor?.document.languageId;
        return lang === 'calcpad' || lang === 'plaintext' ? editor : undefined;
    }

    /** Detect the single-line metadata comment at the source editor's cursor. */
    private _computeMetadataBlock(): MetadataCommentBlock | null {
        const editor = this._metadataEditor();
        if (!editor) return null;
        const lines = editor.document.getText().split(/\r?\n/);
        const line = editor.selection.active.line;
        const docKey = editor.document.uri.toString();
        const block = computeMetadataBlock(lines, line, buildSourceDefinitionResolver(lines));
        if (block) block.docKey = docKey;
        return block;
    }

    /** Ask the panel to switch to a given tab id. */
    /** Opens Properties on the UI Overrides section, picking out the saved values `keys` names. */
    public revealUiOverrides(keys: string[]) {
        this._view?.webview.postMessage({ type: 'revealUiOverrides', keys });
    }

    public focusTab(tab: string) {
        this._view?.webview.postMessage({ type: 'focusTab', tab });
    }

    public focusInsertSearch(): void {
        this._pendingInsertSearch = true;
        this._view?.show(false);
        if (this._webviewReady) {
            this._view!.webview.postMessage({ type: 'focusInsertSearch' });
            this._pendingInsertSearch = false;
        }
    }

    /**
     * Tells the panel whether the user is filling a worksheet in rather than editing it — the
     * input form is open, or a compiled worksheet is active — and whether that worksheet has
     * any source behind it. Only `sourceless` greys the tabs that act on source, and the state
     * is remembered so a re-resolved view comes back in step.
     */
    public setInputMode(active: boolean, sourceless: boolean) {
        if (active === this._inputMode && sourceless === this._sourceless) return;
        this._inputMode = active;
        this._sourceless = sourceless;
        this._postInputMode();
    }

    private _postInputMode() {
        this._view?.webview.postMessage({ type: 'inputModeChanged', active: this._sourceless });
    }

    /**
     * Rewrite the metadata comment line the panel edited. The panel sends the
     * 0-based line, its original indentation and trailing quote, and the new
     * data object; we serialize and replace the whole line.
     */
    private async _handleUpdateMetadata(data: {
        line: number;
        endLine?: number;
        indent?: string;
        trailingQuote?: string;
        layout?: MetadataLayout;
        data: MetadataCommentData;
        isNew?: boolean;
        settings?: SettingsValues;
        settingsLine?: number | null;
        settingsEndLine?: number | null;
        settingsLayout?: MetadataLayout;
        ui?: UiDirectiveData;
        uiLine?: number | null;
    }): Promise<void> {
        const editor = this.getSourceEditor?.() ?? vscode.window.activeTextEditor;
        if (!editor || typeof data.line !== 'number') return;

        const document = editor.document;
        const settingsText = data.settings ? serializeSettingsDirective(data.settings, data.settingsLayout) : '';
        let insertedSettings = false;

        await editor.edit(editBuilder => {
            // Metadata comment (desc/params/lint/no-print) — only when it has
            // content. A multi-line comment spans line..endLine; layout preserves
            // its shape (existing keys in place, new keys on the last line).
            if (data.line >= 0 && data.line < document.lineCount) {
                const endLine = Math.min(data.endLine ?? data.line, document.lineCount - 1);
                if (hasMetadataContent(data.data)) {
                    const newText = serializeMetadataComment(data.data, data.indent ?? '', data.trailingQuote ?? '', data.layout);
                    if (data.isNew) {
                        editBuilder.insert(new vscode.Position(data.line, 0), newText + '\n');
                    } else {
                        const range = document.lineAt(data.line).range.with({ end: document.lineAt(endLine).range.end });
                        editBuilder.replace(range, newText);
                    }
                } else if (!data.isNew) {
                    // Every key removed — clearing the last field, or purging the last
                    // saved value — leaves an empty comment, so the comment goes with them.
                    editBuilder.delete(new vscode.Range(
                        document.lineAt(data.line).range.start,
                        document.lineAt(endLine).rangeIncludingLineBreak.end));
                }
            }

            // #settings directive under the cursor. `settingsLine` (0-based) points
            // at the existing directive to rewrite, or null to create a new one at
            // the cursor — so multiple directives can coexist, each edited in place.
            if (data.settings) {
                const dirLine = data.settingsLine ?? null;
                const dirEndLine = Math.min(data.settingsEndLine ?? dirLine ?? 0, document.lineCount - 1);
                const hasExisting = dirLine !== null && dirLine >= 0 && dirLine < document.lineCount;
                const hasSettings = Object.keys(data.settings).length > 0;
                if (hasSettings) {
                    if (hasExisting) {
                        const range = document.lineAt(dirLine!).range.with({ end: document.lineAt(dirEndLine).range.end });
                        editBuilder.replace(range, settingsText);
                    } else {
                        editBuilder.insert(new vscode.Position(data.line, 0), settingsText + '\n');
                        insertedSettings = true;
                    }
                } else if (hasExisting) {
                    const start = document.lineAt(dirLine!).range.start;
                    editBuilder.delete(new vscode.Range(start, document.lineAt(dirEndLine).rangeIncludingLineBreak.end));
                }
            }

            // #UI directive at the cursor. Always a single-line replace — a #UI
            // line never shares a physical line with the comment or #settings
            // edits above, so this never overlaps them.
            if (data.ui && typeof data.uiLine === 'number' && data.uiLine >= 0 && data.uiLine < document.lineCount) {
                const currentLine = document.lineAt(data.uiLine);
                const uiBlock = findUiDirectiveBlock([currentLine.text], 0);
                if (uiBlock) editBuilder.replace(currentLine.range, serializeUiDirective(data.ui, uiBlock));
            }
        });

        // Entered values are held in memory and written out on demand, so an edit to the
        // saved ones has to reach the store too — otherwise the next "Save UI Values"
        // would write the old ones back.
        const overrides = data.data.uiOverrides;
        if (overrides && typeof overrides === 'object' && !Array.isArray(overrides))
            this.onUiOverridesEdited?.(document.uri.toString(), overrides as Record<string, string>);

        // A freshly created directive: park the cursor on it so the re-emitted
        // context binds to it and a repeated Apply edits in place, not duplicates.
        if (insertedSettings) {
            const lines = editor.document.getText().split(/\r?\n/);
            const target = this._nearestLineMatching(lines, settingsText, data.line);
            if (target !== null)
                editor.selection = new vscode.Selection(target, lines[target].length, target, lines[target].length);
        }

        // Re-emit context (comment + refreshed settings) at the current cursor so a
        // repeated Apply edits in place instead of inserting a duplicate.
        const lines = editor.document.getText().split(/\r?\n/);
        const docKey = editor.document.uri.toString();
        const block = computeMetadataBlock(lines, editor.selection.active.line, buildSourceDefinitionResolver(lines));
        if (block) block.docKey = docKey;
        this.updateMetadataContext(block, editor);
    }

    /** 0-based index of the line equal to `text`, closest to `near`; null if none. */
    private _nearestLineMatching(lines: string[], text: string, near: number): number | null {
        let best: number | null = null;
        for (let i = 0; i < lines.length; i++) {
            if (lines[i] !== text) continue;
            if (best === null || Math.abs(i - near) < Math.abs(best - near)) best = i;
        }
        return best;
    }

    public dispose() {
        this._outputChannel.dispose();
    }

    private _getHtmlForWebview(webview: vscode.Webview) {
        // Get the local path to main script run in the webview, then convert it to a uri we can use in the webview.
        const scriptUri = webview.asWebviewUri(vscode.Uri.joinPath(this._extensionUri, 'out', 'CalcpadVuePanel', 'main.js'));
        const styleUri = webview.asWebviewUri(vscode.Uri.joinPath(this._extensionUri, 'out', 'CalcpadVuePanel', 'main.css'));

        this._outputChannel.appendLine(`Script URI: ${scriptUri.toString()}`, 'verbose');
        this._outputChannel.appendLine(`Style URI: ${styleUri.toString()}`, 'verbose');

        // Use a nonce to only allow a specific script to be run.
        const nonce = getNonce();

        return `<!DOCTYPE html>
<html lang="en">
<head>
    <meta charset="UTF-8">
    <meta http-equiv="Content-Security-Policy" content="default-src 'none'; img-src ${webview.cspSource} data:; style-src ${webview.cspSource} 'unsafe-inline'; script-src 'nonce-${nonce}';">
    <meta name="viewport" content="width=device-width, initial-scale=1.0">
    <link href="${styleUri}" rel="stylesheet">
    <title>CalcpadCE Vue UI</title>
</head>
<body>
    <div id="app">
        <div style="padding: 20px; text-align: center; color: var(--vscode-descriptionForeground);">
            Loading Vue.js CalcpadCE UI...
            <br><small>If this message persists, check the developer console for errors</small>
        </div>
    </div>
    <script nonce="${nonce}" src="${scriptUri}"></script>
</body>
</html>`;
    }
}

// A CSP nonce is a guessing target, and Math.random is a seeded PRNG whose stream is
// recoverable from a few outputs, so this takes OS entropy instead. base64url keeps it valid
// inside the CSP header without escaping.
function getNonce() {
    return crypto.randomBytes(24).toString('base64url');
}
