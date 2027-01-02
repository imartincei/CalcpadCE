import * as monaco from 'monaco-editor';
import { editorFontSizePx } from 'calcpad-frontend/vue/zoom';
import { DEFAULT_COMPLETION_DELAY_MS } from 'calcpad-frontend/types/settings';
import { calcpadLanguageConfiguration, calcpadMonarchLanguage } from './language';
import { calcpadDarkTheme, calcpadLightTheme } from './theme';

/**
 * Register the CalcPad language and theme with Monaco.
 * Call this once before creating any editors. Calcpad highlighting comes from the server's
 * semantic tokens; the Monarch tokenizer only colors #html/#markdown content.
 */
export function registerCalcpadLanguage(): void {
    monaco.languages.register({ id: 'calcpad', extensions: ['.cpd', '.cpdz'] });
    monaco.languages.setLanguageConfiguration('calcpad', calcpadLanguageConfiguration);
    monaco.languages.setMonarchTokensProvider('calcpad', calcpadMonarchLanguage);
}

export function registerCalcpadTheme(): void {
    monaco.editor.defineTheme('calcpad-dark', calcpadDarkTheme);
    monaco.editor.defineTheme('calcpad-light', calcpadLightTheme);
}

/**
 * Switch Monaco to the matching CalcPad theme. Called by the app-theme
 * applier whenever the resolved theme (system → light/dark, or an explicit
 * choice) changes.
 */
export function setCalcpadEditorTheme(resolved: 'light' | 'dark'): void {
    monaco.editor.setTheme(resolved === 'light' ? 'calcpad-light' : 'calcpad-dark');
}

export interface CalcpadEditorOptions {
    value?: string;
    readOnly?: boolean;
    fontSize?: number;
    fontFamily?: string;
    wordWrap?: 'on' | 'off';
    completionDelayMs?: number;
}

const SYSTEM_FONT_STACK = "ui-monospace, 'Cascadia Code', 'Fira Code', Consolas, 'Courier New', monospace";
const JULIA_FONT_STACK = "'JuliaMono', 'Cascadia Code', 'Fira Code', Consolas, 'Courier New', monospace";

/**
 * Build the Monaco `fontFamily` value from a chosen primary font. The special value `"system"`
 * (or empty) drops JuliaMono from the stack; anything else is prepended as a family name.
 */
export function resolveEditorFontFamily(name: string | undefined): string {
    const trimmed = (name ?? '').trim();
    if (!trimmed || trimmed.toLowerCase() === 'system') return SYSTEM_FONT_STACK;
    if (trimmed === 'JuliaMono') return JULIA_FONT_STACK;
    return `'${trimmed}', ${JULIA_FONT_STACK}`;
}

/**
 * Monaco measures glyph widths once when an editor is created, so a web font loading
 * asynchronously leaves the cursor/glyph grid misaligned on first paint. Force the chosen
 * primary family to load, then re-measure all editors.
 */
export function remeasureEditorFontsWhenReady(family = 'JuliaMono', fontSizePx = editorFontSizePx.value): void {
    if (!('fonts' in document)) return;
    const trimmed = (family ?? '').trim();
    const primary = !trimmed || trimmed.toLowerCase() === 'system' ? 'JuliaMono' : trimmed;
    Promise.all([
        document.fonts.load(`${fontSizePx}px "${primary}"`),
        document.fonts.load(`bold ${fontSizePx}px "${primary}"`),
    ])
        .catch(() => undefined)
        .then(() => monaco.editor.remeasureFonts());
}

/**
 * Create a CalcPad-configured Monaco editor.
 * Caller must set up MonacoEnvironment workers before calling this.
 */
export function createCalcpadEditor(
    container: HTMLElement,
    options?: CalcpadEditorOptions
): monaco.editor.IStandaloneCodeEditor {
    const editor = monaco.editor.create(container, {
        language: 'calcpad',
        // Theme is set globally by setCalcpadEditorTheme() via the app-theme
        // applier — omitted here so it doesn't clobber the current selection.
        value: options?.value ?? '',
        readOnly: options?.readOnly ?? false,
        automaticLayout: true,
        fixedOverflowWidgets: true,
        minimap: { enabled: false },
        fontSize: options?.fontSize ?? editorFontSizePx.value,
        lineHeight: 1.57,
        fontFamily: resolveEditorFontFamily(options?.fontFamily),
        lineNumbers: 'on',
        renderWhitespace: 'none',
        scrollBeyondLastLine: false,
        wordWrap: options?.wordWrap ?? 'on',
        tabSize: 4,
        insertSpaces: true,
        bracketPairColorization: { enabled: true },
        matchBrackets: 'always',
        'semanticHighlighting.enabled': true,
        // Match VS Code's default-but-flipped suggest behavior: Tab accepts
        // the current suggestion, Enter never does. Without this, Enter
        // accepts the suggestion when the suggest widget is open, which
        // surprises users who just want a newline.
        acceptSuggestionOnEnter: 'off',
        acceptSuggestionOnCommitCharacter: false,
        quickSuggestionsDelay: options?.completionDelayMs ?? DEFAULT_COMPLETION_DELAY_MS,
        tabCompletion: 'on',
        // Calcpad source is full of Greek letters, math symbols, and other
        // non-ASCII glyphs — Monaco's unicode highlighter flags all of them.
        unicodeHighlight: {
            ambiguousCharacters: false,
            invisibleCharacters: false,
            nonBasicASCII: false,
        },
    });
    container.classList.add('monaco-workbench');
    editor.onDidDispose(() => {
        container.classList.remove('monaco-workbench');
    });
    return editor;
}
