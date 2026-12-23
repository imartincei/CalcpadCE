import type { MetadataSettingKey } from '../types/catalog';
import type { PdfCommentRef, PdfComment } from '../services/pdf-comment';
import {
    isReservedPdfName, validatePdfSettings, type PdfValidationError,
} from '../types/pdf-settings';
import { isPlainObject } from '../types/catalog';

export type PdfObject = Record<string, unknown>;

export interface PdfPropertyRow {
    name: string;
    value: unknown;
}

/** The PDF section's form: one `pdf` object, its properties as rows so names can clash while typing. */
export interface PdfDraft {
    /** The comment being edited, null when Apply will create one. */
    ref: PdfCommentRef | null;
    pdf: PdfObject;
    properties: PdfPropertyRow[];
    baseline: string;
}

export function clonePlain<T>(value: T): T {
    return value === undefined ? value : JSON.parse(JSON.stringify(value));
}

/** JSON with sorted keys, so key order alone never reads as a change. */
export function stableJson(value: unknown): string {
    return JSON.stringify(value, (_key, v) => isPlainObject(v)
        ? Object.fromEntries(Object.entries(v).sort(([a], [b]) => a < b ? -1 : a > b ? 1 : 0))
        : v);
}

export function draftState(draft: Pick<PdfDraft, 'pdf' | 'properties'>): string {
    return stableJson([draft.pdf, draft.properties]);
}

export function newPdfDraft(comment: PdfComment | null): PdfDraft {
    const pdf: PdfObject = isPlainObject(comment?.pdf) ? clonePlain(comment.pdf as PdfObject) : {};
    let properties: PdfPropertyRow[] = [];
    if (isPlainObject(pdf.properties)) {
        properties = Object.entries(pdf.properties).map(([name, value]) => ({ name, value }));
        delete pdf.properties;
    }
    const draft = {
        ref: comment ? { line: comment.line, data: clonePlain(comment.data) } : null,
        pdf,
        properties,
        baseline: '',
    };
    draft.baseline = draftState(draft);
    return draft;
}

/** The `pdf` object the form describes. */
export function draftPdf(draft: Pick<PdfDraft, 'pdf' | 'properties'>): PdfObject {
    const pdf = clonePlain(draft.pdf);
    const named = draft.properties.filter(row => row.name !== '');
    if (named.length) pdf.properties = Object.fromEntries(named.map(row => [row.name, row.value]));
    return pdf;
}

/** Whether a form parked for one document has since been written to its own comment. */
export function isDraftApplied(draft: PdfDraft, comments: PdfComment[]): boolean {
    const own = draft.ref
        ? comments.find(c => c.line === draft.ref!.line)
        : comments.length === 1 ? comments[0] : undefined;
    return !!own && stableJson(own.pdf) === stableJson(draftPdf(draft));
}

/** Errors by property row index. */
export function propertyRowErrors(rows: PdfPropertyRow[]): Map<number, string> {
    const errors = new Map<number, string>();
    const names = rows.map(r => r.name.toLowerCase());
    rows.forEach((row, i) => {
        if (row.name === '') {
            if (String(row.value) !== '') errors.set(i, 'A property needs a name');
        } else if (names.indexOf(names[i]) !== names.lastIndexOf(names[i])) {
            errors.set(i, `Duplicate name '${row.name}'`);
        } else {
            const [error] = validatePdfSettings({ properties: { [row.name]: row.value } });
            if (error) errors.set(i, error.message);
            else if (isReservedPdfName(row.name)) errors.set(i, `'${row.name}' is a reserved name`);
        }
    });
    return errors;
}

/** Unknown fields print as typed, so they warn rather than block Apply. */
export function isPdfWarning(error: PdfValidationError): boolean {
    return error.message.startsWith('Unknown field');
}

type Translate = (key: string, params?: Record<string, unknown>) => string;

// Messages quoting user text come first; `s` lets a name hold line breaks.
const PATTERNS: [RegExp, string, ...string[]][] = [
    [/^Unknown field '(.+)'$/s, "Unknown field '{name}'", 'name'],
    [/^Duplicate name '(.+)'$/s, "Duplicate name '{name}'", 'name'],
    [/^'(.+)' is a reserved name$/s, "'{name}' is a reserved name", 'name'],
    [/^'(.+)' must be text, a number, or true\/false$/s, "'{name}' must be text, a number, or true/false", 'name'],
    [/^'(.+)' must be an object$/s, "'{name}' must be an object", 'name'],
    [/^'(.+)' must be a list$/, "'{name}' must be a list", 'name'],
    [/^An absolute item needs '(.+)'$/, "An absolute item needs '{name}'", 'name'],
    [/^(.+) must be true or false$/, '{label} must be true or false', 'label'],
    [/^(.+) must be text$/, '{label} must be text', 'label'],
    [/^(.+) must be one of: (.+)$/, '{label} must be one of: {options}', 'label', 'options'],
    [/^(.+) must be (.+)$/, '{label} must be {hint}', 'label', 'hint'],
];

/** Fixed messages, the only ones safe to use as keys: vue-i18n compiles an unknown key. */
const STATIC_MESSAGES = new Set([
    'A property needs a name',
    'Each item must be an object',
    'Names may use letters, digits, "_", "-", ".", and spaces inside',
]);

/** A catalog key's tooltip; hints are translated apart from the label. */
export function describePdfKey(spec: MetadataSettingKey, t: Translate): string {
    if (spec.key === 'style') return t("Class names from the document's style elements");
    return spec.patternHint && spec.detail.includes(spec.patternHint)
        ? `${t(spec.label)}: ${t(spec.patternHint)}`
        : t(spec.detail);
}

/** The shared validators' English messages, translated. */
export function translatePdfError(message: string, t: Translate): string {
    if (STATIC_MESSAGES.has(message)) return t(message);
    for (const [pattern, key, ...params] of PATTERNS) {
        const match = pattern.exec(message);
        if (!match) continue;
        return t(key, Object.fromEntries(params.map((param, i) => {
            const text = match[i + 1];
            if (param === 'name') return [param, text];
            return [param, param === 'options' ? text.split(', ').map(o => t(o)).join(t(', ')) : t(text)];
        })));
    }
    return message;
}

/** A value as a field shows it; objects and lists as their JSON. */
export function formatPdfValue(value: unknown): string {
    return value !== null && typeof value === 'object' ? JSON.stringify(value) : String(value ?? '');
}
