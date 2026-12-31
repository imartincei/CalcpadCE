import * as monaco from 'monaco-editor';
import { invoke } from '@tauri-apps/api/core';
import { emit, listen } from '@tauri-apps/api/event';
import { getCurrentWindow } from '@tauri-apps/api/window';
import { appDataDir, documentDir, homeDir } from '@tauri-apps/api/path';
import {
    readTextFile,
    writeTextFile,
    readFile as fsReadFile,
    writeFile as fsWriteFile,
    readDir,
    mkdir,
    exists,
    stat,
} from '@tauri-apps/plugin-fs';
import { message as dialogMessage, ask as dialogAsk, confirm as dialogConfirm } from '@tauri-apps/plugin-dialog';
import { open as dialogOpen, save as dialogSave } from './file-dialog';
import { openPath, revealItemInDir } from '@tauri-apps/plugin-opener';
import { Store } from '@tauri-apps/plugin-store';
import { platform } from '@tauri-apps/plugin-os';
import { BaseMessageBridge, type ExportRequest } from 'calcpad-frontend/services/message-bridge/base';
import { getActiveDocumentKey, type ConfirmChoice, type ConfirmThreeWayOptions } from '../editor/bridge';
import {
    getDefaultSettings,
    getDefaultExtras,
    getDefaultSettingsBlob,
    deserializeSettingsBlob,
    serializeSettingsBlob,
    getExtraBool,
    getExtraNumber,
} from 'calcpad-frontend/types/settings';
import type { CalcpadSettings, CalcpadExtras } from 'calcpad-frontend/types/settings';
import type { ExportVariant } from 'calcpad-frontend/types/api';
import { isS3WorkingCopy } from 'calcpad-frontend/services/s3';
import {
    IMAGE_EXTENSIONS,
    bytesToBase64,
    buildImageCommentLine,
    isCompiledPath,
    inlineImageSources,
    MAX_COMPILED_IMAGE_TOTAL_BYTES,
    createReferenceResolver,
    pathBasename,
    pathDirname,
    pathExtension,
    pathRelative,
    pathResolve,
    fetchPdfBrowserStatus,
    installPdfBrowser,
    isBrowserNotFound,
    isBrowserLaunchFailed,
    type PickedImage,
    type InlineImageBudget,
} from 'calcpad-frontend';
import { setAppTheme, coerceAppTheme } from '../editor/app-theme';
import { UNTITLED_TITLE } from '../tabs/tab-manager';
import { FileChangeTracker } from './file-change-tracker';

const SETTINGS_DIR_NAME = 'settings';
const FONTS_DIR_NAME = 'fonts';
const FONT_FILE_EXTENSIONS = ['woff2', 'woff', 'ttf', 'otf'] as const;
const FONT_MIME: Record<string, string> = {
    woff2: 'font/woff2',
    woff: 'font/woff',
    ttf: 'font/ttf',
    otf: 'font/otf',
};
const DEFAULT_PRESET_NAME = 'default';
const ACTIVE_SETTINGS_FILE = 'active-settings.json';
const STORE_FILE = 'storage.json';
const ACTIVE_PRESET_KEY = 'calcpad-active-preset';
const RECENT_FILES_KEY = 'calcpad-recent-files';
/** Store key per Files-tab folder slot; slot 0 keeps the original key. */
const FOLDER_KEYS = ['calcpad-opened-folder', 'calcpad-opened-folder-2'] as const;
type FolderSlot = 0 | 1;
const FOLDER_SLOTS: FolderSlot[] = [0, 1];
const toFolderSlot = (raw: unknown): FolderSlot => (raw === 1 ? 1 : 0);
const FOLDER_CHANGED_EVENT = 'calcpad-folder-changed';
interface FolderChangedPayload { slot: FolderSlot; path: string | null; source: string }
const LAST_DIALOG_DIR_KEY = 'calcpad-last-dialog-dir';
const MAX_RECENT_FILES = 10;

/** The `IFileSystem` reader `inlineImageSources` needs, over the Tauri fs plugin. */
const tauriReader = { readFile: (path: string) => fsReadFile(path) };

/**
 * Applies `accepted[0]` when the chosen path carries none of them. Tauri's save
 * dialog returns the typed name verbatim and never reports which filter was
 * selected, so on GTK a name typed without an extension comes back bare — which
 * for `.cpdz` would silently produce a plain text file.
 */
function withExtension(filePath: string, accepted: string[]): string {
    if (accepted.length === 0 || accepted.includes('*')) return filePath;
    const ext = pathExtension(filePath);
    return accepted.some(a => a.toLowerCase() === ext) ? filePath : `${filePath}.${accepted[0]}`;
}

/**
 * Message bridge for the Tauri desktop platform. Settings JSON files live under
 * `$APPDATA/settings/` and recent files in a plugin-store JSON, while native dialogs,
 * filesystem and clipboard flow through the Tauri JS API plugins.
 */
export class TauriMessageBridge extends BaseMessageBridge {
    private _extraSettings: CalcpadExtras = getDefaultExtras();
    readonly ready: Promise<void>;
    private _lastDialogDir: string | null = null;
    // Original bytes of each open .cpdz, kept only for the composite archives that
    // bundle images — re-encoding needs them to preserve the non-code entries.
    private readonly _compiledOriginals = new Map<string, Uint8Array | undefined>();
    private _activePresetName: string = DEFAULT_PRESET_NAME;
    private _appDataDir: string = '';
    private _settingsDir: string = '';
    private _fontsDir: string = '';
    private _availableFonts: string[] = [];
    private _serverDir: string = '';
    private _serverLogDir: string = '';
    private _platform: string = 'linux';
    private _store: Store | null = null;
    readonly fileTracker = new FileChangeTracker({
        stamp: async (path) => {
            try {
                const info = await stat(path);
                return info.isFile ? { modifiedMs: info.mtime?.getTime() ?? 0, len: info.size } : null;
            } catch {
                return null;
            }
        },
        read: (path) => this.readFromDisk(path),
    });

    constructor(serverUrl: string) {
        super(serverUrl);
        this.ready = this.initialize();
    }

    private async initialize(): Promise<void> {
        this._platform = await platform();
        this._appDataDir = (await appDataDir()).replace(/[\\/]+$/, '');
        this._settingsDir = `${this._appDataDir}/${SETTINGS_DIR_NAME}`;
        this._fontsDir = `${this._appDataDir}/${FONTS_DIR_NAME}`;
        try {
            this._serverDir = (await invoke<string>('server_dir')).replace(/[\\/]+$/, '');
        } catch {
            this._serverDir = '';
        }
        try {
            this._serverLogDir = (await invoke<string>('log_dir')).replace(/[\\/]+$/, '');
        } catch {
            this._serverLogDir = '';
        }
        this._store = await Store.load(STORE_FILE);
        this._lastDialogDir = (await this._store.get<string>(LAST_DIALOG_DIR_KEY)) ?? null;
        // The menu Rust built at setup() has no recents in it yet — this session's
        // first sync carries the list persisted by earlier ones.
        await this.syncRecentFilesMenu(await this.getRecentFiles());
        await this.loadSettingsFromStorage();
        await this.loadUserFonts();
        // Scoped to this window: an unscoped listener answers every `emit_to` whatever
        // its target, so a second window would open files meant for the first.
        await listen<string>('open-file-request', (evt) => {
            void this.handleOpenFileByPath(evt.payload);
        }, { target: getCurrentWindow().label });
        await listen<FolderChangedPayload>(FOLDER_CHANGED_EVENT, (evt) => {
            if (evt.payload.source === getCurrentWindow().label) return;
            void this.postFolder(toFolderSlot(evt.payload.slot), evt.payload.path);
        });
    }

    getExtraSetting(key: string): string | undefined {
        return this._extraSettings[key];
    }

    setExtraSetting(key: string, value: string): void {
        this.persistSetting(key, value);
    }

    private persistSetting(key: string, value: string): void {
        this._extraSettings[key] = value;
        void this.saveActiveSettings();
    }

    // ---- BaseMessageBridge hooks ----

    protected async persistSettings(_settings: CalcpadSettings): Promise<void> {
        await this.saveActiveSettings();
    }

    protected async resetSettingsBackend(): Promise<void> {
        await this.readPresetInto(DEFAULT_PRESET_NAME);
        await this.setActivePresetName(DEFAULT_PRESET_NAME);
        await this.saveActiveSettings();
    }

    protected async afterResetSettings(): Promise<void> {
        await this.handleGetSettings();
    }

    protected async showAlert(title: string, message: string, kind: 'info' | 'warning' | 'error'): Promise<void> {
        await dialogMessage(message, { title, kind, okLabel: 'OK' });
    }

    protected coerceColorTheme(raw: string | undefined | null): string {
        return coerceAppTheme(raw);
    }

    protected applyColorTheme(theme: string): void {
        setAppTheme(coerceAppTheme(theme));
    }

    protected async pickImageSrc(): Promise<string | null> {
        const selected = await dialogOpen({
            title: 'Insert Image',
            multiple: false,
            defaultPath: this.getDialogDefaultPath(),
            filters: [
                { name: 'Images', extensions: [...IMAGE_EXTENSIONS] },
                { name: 'All Files', extensions: ['*'] },
            ],
        });
        if (!selected || Array.isArray(selected)) return null;
        this.rememberDialogDir(selected);
        return this.referenceForImagePath(selected);
    }

    /**
     * Build the `<img src>` reference for an image already on disk: relative to
     * the document when the image sits inside the document's folder tree,
     * otherwise an absolute (forward-slash) path.
     */
    private referenceForImagePath(target: string): string {
        const docPath = this.activeTabFilePath();
        const docDir = docPath ? pathDirname(docPath) : '';
        if (docDir) {
            const normDir = docDir.replace(/\\/g, '/').replace(/\/+$/, '');
            const normTarget = target.replace(/\\/g, '/');
            if (normTarget.toLowerCase().startsWith(normDir.toLowerCase() + '/')) {
                return pathRelative(docDir, target);
            }
        }
        return target.replace(/\\/g, '/');
    }

    protected canSaveImageToDisk(): boolean {
        return true;
    }

    protected s3WorkingCopyPath(): string | null {
        const path = this.activeTabFilePath();
        return isS3WorkingCopy(path) ? path : null;
    }

    protected canSaveImageRelativeToDocument(): boolean {
        return !!this.activeTabFilePath();
    }

    /**
     * Replace on-disk `<img src>` references in rendered HTML with base64 data URIs so the
     * sandboxed preview iframe can render them, leaving remote/data URIs untouched.
     * `Calcpad.Core.ImageReferences` has already resolved every token and environment
     * variable, so only a relative `src` is left, which needs the active tab's folder.
     *
     * `budget` bounds the total inlined bytes, which the preview passes and an export does
     * not — a written file keeps every image.
     */
    async inlineDocumentImages(html: string, budget?: InlineImageBudget): Promise<string> {
        const documentDir = this.activeTabDirectory();
        return inlineImageSources(html, tauriReader, (src) => pathResolve(documentDir, src), budget);
    }

    /**
     * A compiled worksheet holds `.cpd` source, not rendered HTML, so its image
     * references are still as authored and need the full token/environment-variable
     * resolver rather than the plain join {@link inlineDocumentImages} uses.
     */
    protected async buildCompiledSource(content: string): Promise<string> {
        const documentDir = this.activeTabDirectory();
        const resolve = createReferenceResolver(
            content, documentDir, (raw) => this.expandEnvVars(raw), pathResolve, () => this.getHomeDir());
        return inlineImageSources(content, tauriReader, resolve, {
            maxTotalBytes: MAX_COMPILED_IMAGE_TOTAL_BYTES,
            onExceeded: 'fail',
        });
    }

    /**
     * The current user's home directory, for the `{user}` path-root token. There is no single
     * env var name that holds it on every platform the way `expandEnvVars` can otherwise treat
     * uniformly, so this asks the Tauri host for whichever one applies.
     */
    async getHomeDir(): Promise<string | null> {
        try {
            return (await invoke<string | null>('get_env', { name: this._platform === 'windows' ? 'USERPROFILE' : 'HOME' })) ?? null;
        } catch {
            return null;
        }
    }

    protected async saveImageToImagesFolder(img: PickedImage): Promise<string | null> {
        const docPath = this.activeTabFilePath();
        if (!docPath) return null;
        const docDir = pathDirname(docPath);
        const sep = docDir.includes('\\') ? '\\' : '/';
        const imagesDir = `${docDir}${sep}images`;
        try { await mkdir(imagesDir, { recursive: true }); } catch { /* exists */ }
        const filename = await this.uniqueFilename(imagesDir, img.filename, sep);
        await fsWriteFile(`${imagesDir}${sep}${filename}`, img.data);
        return `./images/${filename}`;
    }

    protected async saveImageToCustomPath(img: PickedImage): Promise<string | null> {
        const docPath = this.activeTabFilePath();
        const docDir = docPath ? pathDirname(docPath) : '';
        const startDir = docDir || (this.getDialogDefaultPath() ?? '');
        const sep = startDir.includes('\\') ? '\\' : '/';
        const savePath = await dialogSave({
            title: 'Save Image',
            defaultPath: startDir ? `${startDir}${sep}${img.filename}` : img.filename,
            filters: [{ name: 'Images', extensions: [...IMAGE_EXTENSIONS] }],
        });
        if (!savePath) return null;
        this.rememberDialogDir(savePath);
        await fsWriteFile(savePath, img.data);
        // Relative to the document when it's saved; an absolute path otherwise
        // (an untitled document has no folder to be relative to).
        return docDir ? pathRelative(docDir, savePath) : savePath.replace(/\\/g, '/');
    }

    /** Append `-1`, `-2`, … to `filename` until it doesn't collide in `dir`. */
    private async uniqueFilename(dir: string, filename: string, sep: string): Promise<string> {
        const dot = filename.lastIndexOf('.');
        const base = dot > 0 ? filename.slice(0, dot) : filename;
        const ext = dot > 0 ? filename.slice(dot) : '';
        let candidate = filename;
        let counter = 1;
        while (await exists(`${dir}${sep}${candidate}`)) {
            candidate = `${base}-${counter}${ext}`;
            counter++;
        }
        return candidate;
    }

    protected async saveExportedFile(req: ExportRequest): Promise<string | null> {
        if (req.openDirectly) {
            const filename = pathBasename(this.getExportDefaultPath(req) ?? req.defaultName);
            const filePath = await invoke<string>('create_export_path', { filename });
            const bytes = req.data instanceof Uint8Array ? req.data : new Uint8Array(req.data as ArrayBuffer);
            await fsWriteFile(filePath, bytes);
            await this.openPathSafe(filePath);
            return filePath;
        }
        const chosen = await dialogSave({
            title: req.dialogTitle,
            defaultPath: this.getExportDefaultPath(req),
            filters: [{ name: `${req.dialogTitle} Files`, extensions: req.extensions }],
        });
        if (!chosen) return null;
        const filePath = withExtension(chosen, req.extensions);
        this.rememberDialogDir(filePath);
        if (typeof req.data === 'string') {
            await writeTextFile(filePath, req.data);
        } else {
            const bytes = req.data instanceof Uint8Array
                ? req.data
                : new Uint8Array(req.data as ArrayBuffer);
            await fsWriteFile(filePath, bytes);
        }
        return filePath;
    }

    protected async buildFileContext(_content: string): Promise<{ sourceFilePath?: string }> {
        const sourceFilePath = this.activeTabFilePath() || undefined;
        return { sourceFilePath };
    }

    protected getVariablesOrigin(): string {
        return 'desktop-editor';
    }

    protected async buildSettingsResponseExtras(): Promise<Record<string, unknown>> {
        return {
            activeConfig: this._activePresetName,
            availableConfigs: await this.listPresets(),
            availableFonts: [...this._availableFonts],
        };
    }

    protected async runPdfPreflight(): Promise<boolean> {
        const status = await fetchPdfBrowserStatus(this.apiClient.getBaseUrl(), this.apiClient.authHeaders());
        // A null status means the endpoint is unreachable or predates this contract —
        // let the export run and report whatever it actually hits.
        if (!status || status.available) return true;
        return await this.offerBrowserDownload(status.downloadSizeMb);
    }

    protected async generatePdfBytes(
        content: string,
        apiSettings: unknown,
        sourceFilePath: string | undefined,
        variant: ExportVariant,
    ): Promise<ArrayBuffer | null> {
        const rendered = await this.renderForExport(content, apiSettings, sourceFilePath, variant);
        if (rendered == null) throw new Error('HTML convert produced no output');

        // The headless browser has no filesystem access, so on-disk images have to travel
        // as data URIs.
        const html = await this.inlineDocumentImages(rendered);

        return this.apiClient.pdf(html, this.getEffectivePdfOptions(content));
    }

    protected async onPdfError(err: unknown): Promise<boolean> {
        const msg = err instanceof Error ? err.message : String(err);
        this.postToVue({ type: 'pdfError', message: `PDF export failed: ${msg}` });
        this.handleGetServerLog();

        // The export is retried only if the user accepts the download, so the retry
        // starts from a state where a browser actually exists.
        if (isBrowserNotFound(err))
            return await this.offerBrowserDownload(err.downloadSizeMb);

        if (isBrowserLaunchFailed(err)) {
            try {
                return await dialogAsk(msg, {
                    title: 'Browser failed to start',
                    kind: 'warning',
                    okLabel: 'Retry',
                    cancelLabel: 'Close',
                });
            } catch {
                return false;
            }
        }

        try {
            await dialogMessage(msg, { title: 'Failed to generate PDF', kind: 'error', okLabel: 'OK' });
        } catch {
            /* output panel already carries the error */
        }
        return false;
    }

    protected async onExportError(message: string): Promise<void> {
        await super.onExportError(message);
        try {
            await dialogMessage(message, { title: 'Export failed', kind: 'error', okLabel: 'OK' });
        } catch {
            /* output panel already carries the message */
        }
    }

    protected onOpenLogsFolder(): void {
        void this.handleOpenLogsFolder();
    }

    protected onOpenFontsFolder(): void {
        void this.handleOpenFontsFolder();
    }

    protected onRefreshFonts(): void {
        void (async () => {
            await this.loadUserFonts();
            this.postToVue({
                type: 'availableFontsChanged',
                availableFonts: [...this._availableFonts],
            });
        })();
    }

    protected handlePlatformMessage(message: any): boolean {
        switch (message.type) {
            case 'saveNamedConfig':
                this.handleSavePreset(message.name);
                return true;
            case 'switchConfig':
                this.handleLoadPreset(message.name);
                return true;
            case 'openSettingsFolder':
                this.handleOpenSettingsFolder();
                return true;
            case 'getPrettifySettings':
                this.handleGetPrettifySettings();
                return true;
            case 'updatePrettifyIndentStyle':
                this.persistSetting('prettifyIndentStyle', message.value);
                return true;
            case 'updatePrettifyIndentSize':
                this.persistSetting('prettifyIndentSize', String(message.value));
                return true;
            case 'updatePrettifyTrim':
                this.persistSetting('prettifyTrimTrailingWhitespace', String(message.value));
                return true;
            case 'prettifyDocument':
                this.handlePrettifyDocument();
                return true;
            case 'getServerLog':
                this.handleGetServerLog();
                return true;
            case 'openFolder':
                this.handleOpenFolder(toFolderSlot(message.slot));
                return true;
            case 'readDirectory':
                this.handleReadDirectory(message.path);
                return true;
            case 'getOpenedFolder':
                this.handleGetOpenedFolder(message.slot === undefined ? FOLDER_SLOTS : [toFolderSlot(message.slot)]);
                return true;
            case 'openFileByPath':
                this.handleOpenFileByPath(message.path);
                return true;
            case 'openContainingFolder':
                this.handleOpenContainingFolder(message.path);
                return true;
            case 'closeFolder':
                this.handleCloseFolder(toFolderSlot(message.slot));
                return true;
            case 'insertFileReference':
                this.handleInsertFileReference(message.path, message.kind, !!message.absolute);
                return true;
        }
        return false;
    }

    // ---- Dialog defaults ----

    private getDialogDefaultPath(): string | undefined {
        return this._lastDialogDir ?? undefined;
    }

    /**
     * Default path for an export Save dialog: the active document's name with the
     * export's extension swapped in (e.g. `report.cpd` → `report.html`), placed in
     * the document's folder — mirroring how Save As prefills the `.cpd` name.
     */
    private getExportDefaultPath(req: ExportRequest): string | undefined {
        const ext = req.extensions[0];
        const activePath = this.activeTabFilePath();
        const source = activePath || this.activeTabTitle();
        if (!source) return this.getDialogDefaultPath();
        const base = pathBasename(source).replace(/\.[^./\\]+$/, '') || 'calcpad-output';
        const name = ext ? `${base}.${ext}` : base;
        const dir = activePath ? pathDirname(activePath) : this._lastDialogDir;
        return dir ? pathResolve(dir, name) : name;
    }

    private async getSaveDialogDefaultPath(): Promise<string | undefined> {
        const activePath = this.activeTabFilePath();
        if (isS3WorkingCopy(activePath)) return pathResolve(await this.dirOutsideS3(), pathBasename(activePath!));
        if (activePath) return activePath;
        const title = this.activeTabTitle() || UNTITLED_TITLE;
        const name = /\.[^./\\]+$/.test(title) ? title : `${title}.cpd`;
        const dir = this._lastDialogDir;
        return dir ? pathResolve(dir, name) : name;
    }

    private rememberDialogDir(pathOrFile: string | null | undefined, isDirectory = false): void {
        if (!pathOrFile) return;
        this._lastDialogDir = isDirectory ? pathOrFile : pathDirname(pathOrFile) || pathOrFile;
        void this.persistDialogDir(this._lastDialogDir);
    }

    /** So Open/Save dialogs still start where the user left off after a restart. */
    private async persistDialogDir(dir: string): Promise<void> {
        try {
            await this._store?.set(LAST_DIALOG_DIR_KEY, dir);
            await this._store?.save();
        } catch {
            /* stays in memory for this session */
        }
    }

    async confirmThreeWay(opts: ConfirmThreeWayOptions): Promise<ConfirmChoice> {
        try {
            return await invoke<ConfirmChoice>('confirm_three_way', {
                title: opts.title,
                message: opts.message,
                yesLabel: opts.yesLabel,
                noLabel: opts.noLabel,
            });
        } catch {
            // A dialog that never opened must not be read as consent to discard.
            return 'cancel';
        }
    }

    // ---- S3 check-out prompts ----

    async s3Confirm(title: string, message: string, choices: { id: string; label: string }[]): Promise<string | null> {
        const [first, second] = choices;
        if (!second)
            return await dialogConfirm(message, { title, kind: 'warning', okLabel: first.label }) ? first.id : null;
        const answer = await this.confirmThreeWay({ title, message, yesLabel: first.label, noLabel: second.label });
        return answer === 'yes' ? first.id : answer === 'no' ? second.id : null;
    }

    /** The last dialog folder, unless it is the working folder for check-outs. */
    private async dirOutsideS3(): Promise<string> {
        const last = this.getDialogDefaultPath();
        return last && !isS3WorkingCopy(`${last}/`) ? last
            : documentDir().catch(() => homeDir()); // Linux may have no documents folder
    }

    /** Where to keep a copy outside the S3 folders, so it never starts in one. */
    async s3PickKeepAs(suggestedName: string, extension: string): Promise<string | null> {
        const selected = await dialogSave({
            title: 'Save File',
            defaultPath: pathResolve(await this.dirOutsideS3(), suggestedName),
            filters: [{ name: extension, extensions: [extension] }],
        });
        if (!selected) return null;
        return selected.toLowerCase().endsWith(`.${extension.toLowerCase()}`) ? selected : `${selected}.${extension}`;
    }

    async s3Reveal(path: string): Promise<void> {
        await revealItemInDir(path);
    }

    s3Alert(message: string): void {
        void this.showAlert('S3', message, 'warning');
    }

    // ---- File operations (exposed for menu actions) ----

    /**
     * Widens the fs read scope to the picked document's folder, since the dialog grants only
     * the file itself while `inlineImageSources` reads paths resolved against its directory.
     * Rust rejects any path the scope doesn't already cover, so a failure here just leaves
     * images uninlined.
     */
    private async allowDocumentDir(filePath: string): Promise<void> {
        try {
            await invoke('allow_document_dir', { path: filePath });
        } catch {
            /* stays scoped to the picked file */
        }
    }

    async openFile(): Promise<{ path: string; content: string } | null> {
        const selected = await dialogOpen({
            title: 'Open File',
            multiple: false,
            defaultPath: this.getDialogDefaultPath(),
            filters: [
                { name: 'CalcpadCE Files', extensions: ['cpd', 'cpdz'] },
                { name: 'CalcpadCE Compiled', extensions: ['cpdz'] },
                { name: 'All Files', extensions: ['*'] },
            ],
        });
        if (!selected || Array.isArray(selected)) return null;
        this.rememberDialogDir(selected);
        await this.allowDocumentDir(selected);
        const content = await this.readFile(selected);
        return { path: selected, content };
    }

    async saveFile(filePath: string, content: string): Promise<void> {
        this.rememberDialogDir(filePath);
        await this.fileTracker.exclusive(() => this.writeTracked(filePath, filePath, content));
    }

    /** Writes `content` to `targetPath`; a .cpdz carries over the images bundled in `sourcePath`. */
    private async writeTracked(sourcePath: string, targetPath: string, content: string): Promise<void> {
        if (isCompiledPath(targetPath)) {
            await this.writeCompiled(sourcePath, targetPath, content);
        } else {
            await writeTextFile(targetPath, content);
        }
        await this.fileTracker.noteWritten(targetPath, content);
    }

    /**
     * Saves `content` beside `filePath` as e.g. `name (mine).cpd`, returning the new path.
     * Safe to call from the tracker's change handler, unlike saveFile.
     */
    async saveSiblingCopy(filePath: string, label: string, content: string): Promise<string> {
        const dir = pathDirname(filePath);
        const sep = dir.includes('\\') ? '\\' : '/';
        const name = pathBasename(filePath);
        const dot = name.lastIndexOf('.');
        const base = dot > 0 ? name.slice(0, dot) : name;
        const ext = dot > 0 ? name.slice(dot) : '';
        const target = `${dir}${sep}${await this.uniqueFilename(dir, `${base} (${label})${ext}`, sep)}`;
        await this.writeTracked(filePath, target, content);
        return target;
    }

    async readFile(filePath: string): Promise<string> {
        // Stamped before reading, so a write landing mid-read still shows up as a change.
        const stamp = await this.fileTracker.stampOf(filePath);
        const content = await this.readFromDisk(filePath);
        this.fileTracker.noteRead(filePath, content, stamp);
        return content;
    }

    private async readFromDisk(filePath: string): Promise<string> {
        if (!isCompiledPath(filePath)) return readTextFile(filePath);

        const bytes = await fsReadFile(filePath);
        const decoded = await this.apiClient.decodeCpdz(bytes);
        if (!decoded) throw new Error(`Could not read the compiled worksheet ${filePath}`);
        // Kept so a composite archive's images survive the next save.
        this._compiledOriginals.set(filePath, decoded.composite ? bytes : undefined);
        return decoded.content;
    }

    /**
     * Writes a .cpdz, re-encoding from the current text. A composite archive is
     * rebuilt from the bytes captured on read, so its images are carried over.
     */
    private async writeCompiled(sourcePath: string, filePath: string, content: string): Promise<void> {
        const encoded = await this.apiClient.encodeCpdz(content, this._compiledOriginals.get(sourcePath));
        if (!encoded) throw new Error(`Could not write the compiled worksheet ${filePath}`);
        await fsWriteFile(filePath, encoded);
    }

    async getRecentFiles(): Promise<string[]> {
        try {
            const list = await this._store?.get<string[]>(RECENT_FILES_KEY);
            return Array.isArray(list) ? list : [];
        } catch {
            return [];
        }
    }

    /**
     * Mirrors the recent list into the native File → Open Recent submenu, which
     * Rust has to rebuild to change. Failing to redraw a menu is not worth failing
     * the save or open that triggered it, so errors are swallowed.
     */
    private async syncRecentFilesMenu(paths: string[]): Promise<void> {
        try {
            await invoke('set_recent_files', { paths });
        } catch {
            /* menu keeps its previous entries */
        }
    }

    async addRecentFile(path: string): Promise<void> {
        const list = await this.getRecentFiles();
        const filtered = list.filter(p => p !== path);
        filtered.unshift(path);
        const trimmed = filtered.slice(0, MAX_RECENT_FILES);
        if (this._store) {
            await this._store.set(RECENT_FILES_KEY, trimmed);
            await this._store.save();
        }
        await this.syncRecentFilesMenu(trimmed);
    }

    async clearRecentFiles(): Promise<void> {
        if (this._store) {
            await this._store.set(RECENT_FILES_KEY, []);
            await this._store.save();
        }
        await this.syncRecentFilesMenu([]);
    }

    /** `content` may be a function of the chosen path, for content that depends on the file name. */
    async saveFileAs(content: string | ((filePath: string) => string)): Promise<string | null> {
        const filePath = await dialogSave({
            title: 'Save File',
            defaultPath: await this.getSaveDialogDefaultPath(),
            filters: [
                { name: 'CalcpadCE Files', extensions: ['cpd'] },
                { name: 'CalcpadCE Compiled', extensions: ['cpdz'] },
                { name: 'All Files', extensions: ['*'] },
            ],
        });
        if (!filePath) return null;
        this.rememberDialogDir(filePath);
        await this.allowDocumentDir(filePath);
        await this.saveFile(filePath, typeof content === 'function' ? content(filePath) : content);
        return filePath;
    }

    // ---- Folder browser ----

    async getOpenedFolder(slot: FolderSlot = 0): Promise<string | null> {
        try {
            const raw = await this._store?.get<string>(FOLDER_KEYS[slot]);
            return (raw ?? '').trim() || null;
        } catch {
            return null;
        }
    }

    async listDirectory(dirPath: string): Promise<Array<{ name: string; path: string; isDirectory: boolean }>> {
        try {
            const entries = await readDir(dirPath);
            const sep = dirPath.includes('\\') ? '\\' : '/';
            const normalizedDir = dirPath.replace(/[\\/]+$/, '');
            return entries
                .filter(e => e.name !== '.' && e.name !== '..')
                .map(e => {
                    const node = {
                        name: e.name,
                        path: `${normalizedDir}${sep}${e.name}`,
                        isDirectory: !!e.isDirectory,
                    };
                    return node.isDirectory ? node : Object.freeze(node);
                })
                .sort((a, b) => {
                    if (a.isDirectory !== b.isDirectory) return a.isDirectory ? -1 : 1;
                    return a.name.localeCompare(b.name);
                });
        } catch {
            return [];
        }
    }

    private async handleOpenFolder(slot: FolderSlot): Promise<void> {
        const folder = await dialogOpen({
            title: 'Open Folder',
            directory: true,
            multiple: false,
            recursive: true,
            defaultPath: this.getDialogDefaultPath(),
        });
        if (!folder || Array.isArray(folder)) return;
        this.rememberDialogDir(folder, true);
        if (this._store) {
            await this._store.set(FOLDER_KEYS[slot], folder);
            await this._store.save();
        }
        await this.postFolder(slot, folder);
        this.broadcastFolder(slot, folder);
    }

    private async postFolder(slot: FolderSlot, folder: string | null): Promise<void> {
        const entries = folder ? await this.listDirectory(folder) : [];
        this.postToVue({ type: 'folderOpened', slot, path: folder, entries });
    }

    private broadcastFolder(slot: FolderSlot, path: string | null): void {
        const payload: FolderChangedPayload = { slot, path, source: getCurrentWindow().label };
        void emit(FOLDER_CHANGED_EVENT, payload).catch(() => { /* other windows just won't sync */ });
    }

    private async handleReadDirectory(dirPath: string): Promise<void> {
        if (!dirPath) return;
        const entries = await this.listDirectory(dirPath);
        this.postToVue({ type: 'folderContents', path: dirPath, entries });
    }

    private async handleGetOpenedFolder(slots: FolderSlot[]): Promise<void> {
        for (const slot of slots) {
            await this.postFolder(slot, await this.getOpenedFolder(slot));
        }
    }

    private async handleOpenFileByPath(filePath: string): Promise<void> {
        if (!filePath || typeof filePath !== 'string') return;
        window.dispatchEvent(new CustomEvent('calcpad-open-file', { detail: { path: filePath } }));
    }

    private async handleCloseFolder(slot: FolderSlot): Promise<void> {
        try {
            if (this._store) {
                await this._store.set(FOLDER_KEYS[slot], '');
                await this._store.save();
            }
        } catch {
            /* nothing persisted yet */
        }
        this.broadcastFolder(slot, null);
    }

    // Reveals rather than opening the parent, so the file manager lands with the
    // item already selected.
    private handleInsertFileReference(filePath: string, kind: 'include' | 'read' | 'image', absolute: boolean): void {
        if (!filePath || typeof filePath !== 'string') return;
        const ref = this.referenceForFilePath(filePath, absolute);
        const line = kind === 'image' ? buildImageCommentLine(ref)
            : kind === 'read' ? `#read M from ${ref}`
            : `#include ${ref}`;
        this._onInsertText?.(line);
    }

    /** Relative falls back to absolute for an untitled document or another drive. */
    private referenceForFilePath(target: string, preferAbsolute: boolean): string {
        const absolute = target.replace(/\\/g, '/');
        const docPath = this.activeTabFilePath();
        if (preferAbsolute || !docPath) return absolute;
        const docDir = pathDirname(docPath);
        const rootOf = (p: string) => p.replace(/\\/g, '/').split('/')[0].toLowerCase();
        return rootOf(docDir) === rootOf(target) ? pathRelative(docDir, target) : absolute;
    }

    private async handleOpenContainingFolder(itemPath: string): Promise<void> {
        if (!itemPath || typeof itemPath !== 'string') return;
        try {
            await revealItemInDir(itemPath);
        } catch (err) {
            console.error(`Failed to reveal ${itemPath}:`, err);
        }
    }

    private async openPathSafe(target: string): Promise<void> {
        await openPath(target);
    }

    // ---- Environment variable expansion ----

    /** Expands `%VAR%`/`$VAR` references against the Tauri host's environment. */
    async expandEnvVars(input: string): Promise<string> {
        const names = new Set<string>();
        for (const m of input.matchAll(/%([^%]+)%/g)) names.add(m[1]);
        for (const m of input.matchAll(/\$([A-Za-z_][A-Za-z0-9_]*)/g)) names.add(m[1]);
        const values: Record<string, string | null> = {};
        for (const name of names) {
            try {
                values[name] = await invoke<string | null>('get_env', { name });
            } catch {
                values[name] = null;
            }
        }
        // Unresolved %VAR% stays literal, matching .NET's ExpandEnvironmentVariables.
        return input
            .replace(/%([^%]+)%/g, (match, n) => values[n] ?? match)
            .replace(/\$([A-Za-z_][A-Za-z0-9_]*)/g, (_, n) => values[n] ?? '');
    }

    /** Resolves `#include`/reference-navigation paths, expanding `{project}`/`{library}`/`{user}` the same way `buildCompiledSource` does. */
    public async resolveIncludePath(rawFileName: string): Promise<string> {
        const serverRoots = this.definitionsService.getCachedPathRoots(getActiveDocumentKey());
        const resolve = createReferenceResolver(
            this.activeTabSourceText(), this.activeTabSourceDir(), (raw) => this.expandEnvVars(raw), pathResolve,
            () => this.getHomeDir(), serverRoots);
        return resolve(rawFileName);
    }

    private activeTabFilePath(): string {
        const tabs = (window as any).calcpadTabs;
        return tabs?.activeTab?.filePath ?? '';
    }

    private activeTabSourceText(): string {
        const tabs = (window as any).calcpadTabs;
        return tabs?.activeModel?.getValue() ?? '';
    }

    private activeTabTitle(): string {
        const tabs = (window as any).calcpadTabs;
        return tabs?.activeTab?.title ?? '';
    }

    private activeTabDirectory(): string {
        return pathDirname(this.activeTabFilePath());
    }

    private activeTabSourceDir(): string {
        const dir = this.activeTabDirectory();
        if (dir) return dir;
        return this._serverDir || this._appDataDir;
    }

    // ---- Prettify ----

    private handleGetPrettifySettings(): void {
        const { indentStyle, indentSize, trim } = this.getPrettifyOptions();
        this.postToVue({
            type: 'prettifySettingsResponse',
            indentStyle,
            indentSize,
            trimTrailingWhitespace: trim,
        });
    }

    private getPrettifyOptions(): { indentStyle: 'space' | 'tab'; indentSize: number; trim: boolean } {
        const indentStyle = this._extraSettings.prettifyIndentStyle === 'space' ? 'space' : 'tab';
        const rawSize = getExtraNumber(this._extraSettings, 'prettifyIndentSize', 4);
        const indentSize = rawSize >= 1 ? rawSize : 4;
        const trim = getExtraBool(this._extraSettings, 'prettifyTrimTrailingWhitespace', true);
        return { indentStyle, indentSize, trim };
    }

    private async handlePrettifyDocument(): Promise<void> {
        const editor = monaco.editor.getEditors()[0];
        const model = editor?.getModel();
        if (!editor || !model) {
            console.warn('[Prettify] No active Monaco editor.');
            return;
        }

        const { indentStyle, indentSize, trim } = this.getPrettifyOptions();
        const indentUnit = indentStyle === 'space' ? ' '.repeat(indentSize) : '\t';

        try {
            const response = await this.apiClient.prettify(model.getValue(), indentUnit, trim);
            if (!response?.content) {
                console.warn('[Prettify] Server returned no content.');
                return;
            }
            editor.executeEdits('prettify', [{ range: model.getFullModelRange(), text: response.content }]);
        } catch (err) {
            console.error('[Prettify] Failed:', err);
        }
    }

    // ---- Server log + browser-missing warning ----

    private async handleGetServerLog(): Promise<void> {
        const path = await this.getServerLogPath();
        if (!path) {
            this.postToVue({
                type: 'serverLogResponse',
                path: '',
                content: '',
                error: this.getServerLogDir()
                    ? 'No server log file found yet.'
                    : 'Server directory not resolved — server log only available in the desktop build.',
            });
            return;
        }
        try {
            const raw = await readTextFile(path);
            const lines = raw.split('\n');
            const tail = lines.length > 200 ? lines.slice(-200) : lines;
            this.postToVue({
                type: 'serverLogResponse',
                path,
                content: tail.join('\n'),
            });
        } catch (err) {
            this.postToVue({
                type: 'serverLogResponse',
                path,
                content: '',
                error: err instanceof Error ? err.message : String(err),
            });
        }
    }

    // The server writes a date-stamped CalcpadServer-yyyyMMdd.log (see the
    // .NET FileLogger). Resolve the newest one — names sort chronologically.
    private async getServerLogPath(): Promise<string | null> {
        const dir = this.getServerLogDir();
        if (!dir) return null;
        try {
            const logs = (await readDir(dir))
                .filter(e => e.isFile && /^CalcpadServer-\d+\.log$/i.test(e.name))
                .map(e => e.name)
                .sort();
            const newest = logs.at(-1);
            return newest ? `${dir}/${newest}` : null;
        } catch {
            return null;
        }
    }

    // No fall back to the resource dir: it sits outside the opener scope (and can be
    // read-only), so an open there would only fail.
    private getServerLogDir(): string | null {
        return this._serverLogDir || null;
    }

    private async handleOpenLogsFolder(): Promise<void> {
        const dir = this.getServerLogDir();
        if (!dir) {
            console.warn('Open Logs Folder: server directory unresolved.');
            return;
        }
        try { await mkdir(dir, { recursive: true }); } catch { /* already exists */ }
        try {
            await this.openPathSafe(dir);
            console.info(`Opened logs folder: ${dir}`);
        } catch (err) {
            const msg = err instanceof Error ? err.message : String(err);
            console.error(`Failed to open logs folder (${dir}): ${msg}`);
        }
    }

    /**
     * Asks whether to download the bundled headless Chromium, and does it if the user agrees;
     * declining leaves the install advice for their platform on screen. Returns true when a
     * browser is now available and the export should proceed.
     */
    private async offerBrowserDownload(downloadSizeMb: number): Promise<boolean> {
        const advice = await this.browserInstallAdvice();
        const size = downloadSizeMb > 0 ? `about ${downloadSizeMb} MB` : 'a few hundred MB';
        const question =
            'PDF export needs a Chromium-family browser, but none was found.\n\n'
            + `CalcpadCE can download a private headless Chromium (${size}) just for exports, `
            + 'or you can install a browser yourself:\n\n'
            + advice
            + '\n\nDownload the bundled Chromium now?';

        let accepted = false;
        try {
            accepted = this._platform === 'linux' ? await this.quickPick!({
                title: 'Chromium browser required for PDF export',
                placeholder: question,
                options: [
                    { label: 'Download Chromium', value: true },
                    { label: 'Not now', value: false },
                ],
            }) === true : await dialogAsk(question, {
                title: 'Chromium browser required for PDF export',
                kind: 'warning',
                okLabel: 'Download Chromium',
                cancelLabel: 'Not now',
            });
        } catch {
            this.postToVue({ type: 'pdfError', message: question });
            return false;
        }

        if (!accepted) {
            this.postToVue({
                type: 'pdfError',
                message: 'PDF export cancelled — no Chromium-family browser available.\n\n' + advice
                    + '\n\nAfter installing one, restart CalcpadCE (Server → Restart App) and try again.',
            });
            return false;
        }

        this.postToVue({ type: 'pdfInfo', message: 'Downloading headless Chromium — this can take a few minutes…' });
        try {
            const path = await installPdfBrowser(this.apiClient.getBaseUrl(), this.apiClient.authHeaders());
            this.postToVue({ type: 'pdfInfo', message: `Chromium ready: ${path}` });
            return true;
        } catch (err) {
            const msg = err instanceof Error ? err.message : String(err);
            this.postToVue({ type: 'pdfError', message: `Chromium download failed: ${msg}` });
            try {
                await dialogMessage(
                    `The download failed: ${msg}\n\nInstall a browser instead:\n\n${advice}`,
                    { title: 'Chromium download failed', kind: 'error', okLabel: 'OK' },
                );
            } catch {
                /* output panel already carries the error */
            }
            return false;
        }
    }

    private async browserInstallAdvice(): Promise<string> {
        if (this._platform === 'windows') {
            return 'Install Microsoft Edge (preinstalled on recent Windows) or Google Chrome.\n'
                + 'If it is installed somewhere unusual, set "BrowserPath" in the appsettings.json\n'
                + 'next to Calcpad.Server.exe, using forward slashes (C:/...).';
        }
        if (this._platform === 'macos') {
            return 'Install Google Chrome from https://www.google.com/chrome/\n'
                + 'or via Homebrew:\n'
                + '    brew install --cask google-chrome';
        }
        const distro = await this.detectLinuxDistro();
        switch (distro) {
            case 'arch':
                return 'Recommended on Arch / CachyOS / Manjaro:\n'
                    + '    sudo pacman -S chromium';
            case 'debian':
                return 'Recommended on Debian / Ubuntu / Mint:\n'
                    + '    sudo apt install chromium    # or chromium-browser\n'
                    + 'Alternatively install Google Chrome from https://www.google.com/chrome/';
            case 'fedora':
                return 'Recommended on Fedora / RHEL:\n'
                    + '    sudo dnf install chromium\n'
                    + 'Or install Google Chrome from https://www.google.com/chrome/';
            case 'opensuse':
                return 'Recommended on openSUSE:\n'
                    + '    sudo zypper install chromium';
            case 'alpine':
                return 'Recommended on Alpine:\n'
                    + '    sudo apk add chromium';
            default:
                return 'Install one of: chromium, google-chrome-stable,\n'
                    + 'or microsoft-edge-stable using your distribution\'s package manager.';
        }
    }

    private async detectLinuxDistro(): Promise<string> {
        try {
            const text = await readTextFile('/etc/os-release');
            const fields: Record<string, string> = {};
            for (const line of text.split('\n')) {
                const eq = line.indexOf('=');
                if (eq <= 0) continue;
                const k = line.slice(0, eq).trim();
                let v = line.slice(eq + 1).trim();
                if (v.startsWith('"') && v.endsWith('"')) v = v.slice(1, -1);
                fields[k] = v.toLowerCase();
            }
            const id = fields['ID'] || '';
            const idLike = fields['ID_LIKE'] || '';
            const all = `${id} ${idLike}`;
            if (/\barch\b|cachyos|manjaro|endeavouros|garuda/.test(all)) return 'arch';
            if (/\bdebian\b|\bubuntu\b|\bmint\b|\bpop\b|\belementary\b/.test(all)) return 'debian';
            if (/\bfedora\b|\brhel\b|\bcentos\b|\brocky\b|\balmalinux\b/.test(all)) return 'fedora';
            if (/\bopensuse\b|\bsuse\b/.test(all)) return 'opensuse';
            if (/\balpine\b/.test(all)) return 'alpine';
        } catch {
            /* /etc/os-release missing */
        }
        return 'unknown';
    }

    // ---- Settings persistence via filesystem JSON ----
    //
    // Layout under $APPDATA/settings/:
    //   active-settings.json — live state, written on every edit
    //   default.json         — pristine defaults, refreshed on every boot
    //   <name>.json          — user-created presets, never written by the editor

    private getSettingsDir(): string { return this._settingsDir; }
    private getPresetPath(name: string): string { return `${this._settingsDir}/${name}.json`; }
    private getActiveSettingsPath(): string { return `${this._settingsDir}/${ACTIVE_SETTINGS_FILE}`; }

    private async ensureSettingsFolder(): Promise<void> {
        try { await mkdir(this._settingsDir, { recursive: true }); } catch { /* exists */ }
        const defaultPath = this.getPresetPath(DEFAULT_PRESET_NAME);
        const blob = getDefaultSettingsBlob();
        try {
            await writeTextFile(defaultPath, JSON.stringify(blob, null, 4));
        } catch {
            /* non-writable — fall back to in-memory defaults */
        }
    }

    private async loadActivePresetName(): Promise<string> {
        try {
            const raw = await this._store?.get<string>(ACTIVE_PRESET_KEY);
            const name = (raw ?? '').trim();
            return name || DEFAULT_PRESET_NAME;
        } catch {
            return DEFAULT_PRESET_NAME;
        }
    }

    private async setActivePresetName(name: string): Promise<void> {
        this._activePresetName = name;
        try {
            if (this._store) {
                await this._store.set(ACTIVE_PRESET_KEY, name);
                await this._store.save();
            }
        } catch { /* best-effort */ }
    }

    private async listPresets(): Promise<string[]> {
        try {
            const entries = await readDir(this._settingsDir);
            const activeBasename = ACTIVE_SETTINGS_FILE.replace(/\.json$/i, '');
            const names = entries
                .filter(e => e.isFile && e.name.toLowerCase().endsWith('.json'))
                .map(e => e.name.slice(0, -'.json'.length))
                .filter(n => n !== activeBasename);
            const rest = names.filter(n => n !== DEFAULT_PRESET_NAME).sort();
            return [DEFAULT_PRESET_NAME, ...rest];
        } catch {
            return [DEFAULT_PRESET_NAME];
        }
    }

    private async loadSettingsFromStorage(): Promise<void> {
        await this.ensureSettingsFolder();
        this._activePresetName = await this.loadActivePresetName();

        const loaded = await this.readActiveSettings();
        if (!loaded) {
            await this.readPresetInto(this._activePresetName);
            await this.saveActiveSettings();
        }
    }

    private async readActiveSettings(): Promise<boolean> {
        const path = this.getActiveSettingsPath();
        try {
            if (!(await exists(path))) return false;
            const raw = await readTextFile(path);
            const parsed = JSON.parse(raw);
            const { settings, extras } = deserializeSettingsBlob(parsed);
            this.settings = settings;
            this._extraSettings = extras;
            return true;
        } catch {
            return false;
        }
    }

    private async readPresetInto(name: string): Promise<void> {
        if (name === DEFAULT_PRESET_NAME) {
            this.settings = getDefaultSettings();
            this._extraSettings = getDefaultExtras();
            return;
        }
        const path = this.getPresetPath(name);
        try {
            const raw = await readTextFile(path);
            const parsed = JSON.parse(raw);
            const { settings, extras } = deserializeSettingsBlob(parsed);
            this.settings = settings;
            this._extraSettings = extras;
        } catch {
            this.settings = getDefaultSettings();
            this._extraSettings = getDefaultExtras();
        }
    }

    private async saveActiveSettings(): Promise<void> {
        const path = this.getActiveSettingsPath();
        const blob = serializeSettingsBlob(this.settings, this._extraSettings);
        await writeTextFile(path, JSON.stringify(blob, null, 4));
    }

    private async handleSavePreset(rawName: string): Promise<void> {
        const name = (rawName ?? '').trim();
        if (!name) return;
        if (name.toLowerCase() === DEFAULT_PRESET_NAME) {
            this.postToVue({
                type: 'saveNamedConfigError',
                message: 'The "default" preset is protected and cannot be overridden.',
            });
            return;
        }
        if (/[\\/:*?"<>|\x00-\x1f]/.test(name)) {
            this.postToVue({
                type: 'saveNamedConfigError',
                message: 'Config name contains invalid characters.',
            });
            return;
        }
        const presetPath = this.getPresetPath(name);
        const blob = serializeSettingsBlob(this.settings, this._extraSettings);
        try {
            await writeTextFile(presetPath, JSON.stringify(blob, null, 4));
        } catch (err) {
            const msg = err instanceof Error ? err.message : String(err);
            this.postToVue({
                type: 'saveNamedConfigError',
                message: `Failed to write preset: ${msg}`,
            });
            return;
        }
        await this.setActivePresetName(name);
        this.handleGetSettings();
    }

    private async handleLoadPreset(name: string): Promise<void> {
        if (!name) return;
        await this.readPresetInto(name);
        await this.setActivePresetName(name);
        await this.saveActiveSettings();
        if (this.settings.server?.url) {
            this.apiClient.setBaseUrl(this.settings.server.url);
        }
        this.handleGetSettings();
    }

    private async handleOpenSettingsFolder(): Promise<void> {
        try { await mkdir(this._settingsDir, { recursive: true }); } catch { /* exists */ }
        try { await this.openPathSafe(this._settingsDir); }
        catch (err) {
            console.error('Failed to open settings folder:', err);
        }
    }

    private async handleOpenFontsFolder(): Promise<void> {
        if (!this._fontsDir) return;
        try { await mkdir(this._fontsDir, { recursive: true }); } catch { /* exists */ }
        try { await this.openPathSafe(this._fontsDir); }
        catch (err) {
            console.error('Failed to open fonts folder:', err);
        }
    }

    /**
     * Scan the user's fonts folder, inject an @font-face rule for each file
     * found, and populate `_availableFonts` with the family names. Font files
     * are read as bytes and encoded as data URIs so they satisfy the CSP
     * `font-src 'self' data:` policy.
     */
    private async loadUserFonts(): Promise<void> {
        this._availableFonts = [];
        if (!this._fontsDir) return;
        try { await mkdir(this._fontsDir, { recursive: true }); } catch { /* exists */ }

        let entries: Awaited<ReturnType<typeof readDir>>;
        try {
            entries = await readDir(this._fontsDir);
        } catch (err) {
            console.warn('Failed to read fonts folder:', err);
            return;
        }

        const styleEl = this.ensureUserFontStyleElement();
        const rules: string[] = [];
        const families = new Set<string>();

        for (const entry of entries) {
            if (!entry.isFile) continue;
            const name = entry.name ?? '';
            const dot = name.lastIndexOf('.');
            if (dot < 0) continue;
            const ext = name.slice(dot + 1).toLowerCase();
            if (!(FONT_FILE_EXTENSIONS as readonly string[]).includes(ext)) continue;
            const family = name.slice(0, dot);
            if (!family || families.has(family)) continue;

            const filePath = `${this._fontsDir}/${name}`;
            try {
                const bytes = await fsReadFile(filePath);
                const mime = FONT_MIME[ext] ?? 'application/octet-stream';
                const dataUri = `data:${mime};base64,${bytesToBase64(bytes)}`;
                const format = ext === 'ttf' ? 'truetype' : ext === 'otf' ? 'opentype' : ext;
                rules.push(
                    `@font-face { font-family: '${family.replace(/'/g, "\\'")}'; font-display: swap; src: url('${dataUri}') format('${format}'); }`,
                );
                families.add(family);
            } catch (err) {
                console.warn(`Failed to load user font ${name}:`, err);
            }
        }

        styleEl.textContent = rules.join('\n');
        this._availableFonts = [...families].sort((a, b) => a.localeCompare(b));
    }

    private ensureUserFontStyleElement(): HTMLStyleElement {
        const id = 'calcpad-user-fonts';
        let el = document.getElementById(id) as HTMLStyleElement | null;
        if (!el) {
            el = document.createElement('style');
            el.id = id;
            document.head.appendChild(el);
        }
        return el;
    }
}
