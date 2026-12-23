import {
    findMetadataCommentBlock,
    hasMetadataContent,
    escapeCommentJson,
    pdfCommentExportValues,
    serializeMetadataComment,
    type MetadataCommentBlock,
    type MetadataCommentData,
} from '../text/metadata-comment';
import { spliceJson } from '../text/json-splice';
import { canonicalKey, isPlainObject } from '../types/catalog';
import { PDF_BAND_KEYS, PDF_ITEM_KEYS } from '../types/pdf-band';
import { PDF_SETTING_KEYS } from '../types/pdf-settings';
import { findMetadataFooter, type LineEdit } from './metadata-footer';

/** One setting a `pdf` comment makes, e.g. `marginTop` or `header.items`. */
export interface PdfCommentSetting {
    path: string;
    /** 0-based opening line of the later comment that wins, or null. */
    overriddenBy: number | null;
}

export interface PdfComment {
    /** 0-based first and last lines. */
    line: number;
    endLine: number;
    /** The whole comment, null when its JSON is invalid. */
    data: MetadataCommentData | null;
    /** The `pdf` value, with recognized keys in their canonical spelling. */
    pdf: unknown;
    /** Invalid JSON, or `pdf` is not an object. */
    malformed: boolean;
    settings: PdfCommentSetting[];
}

/** Identifies a comment as it was when listed. */
export type PdfCommentRef = Pick<PdfComment, 'line' | 'data'>;

export type PdfEditPlan =
    | { status: 'ok'; edits: LineEdit[]; line: number }
    /** No comment matches any more, several do, or its JSON is invalid. */
    | { status: 'changed' | 'ambiguous' | 'malformed' };

export interface PdfInsertPlan {
    edits: LineEdit[];
    /** 0-based line the comment is inserted above. */
    line: number;
}

// Object.hasOwn is newer than the webview type check's lib.
function has(object: object, key: string): boolean {
    return Object.prototype.hasOwnProperty.call(object, key);
}

const TOP_KEYS = [...PDF_SETTING_KEYS.map(s => s.key), 'header', 'footer', 'properties'];
const BAND_KEYS = [...PDF_BAND_KEYS.map(s => s.key), 'items'];
const ITEM_KEYS = PDF_ITEM_KEYS.map(s => s.key);

/** Respells the keys of `value` found in `known`; of two spellings the later wins. */
function respell(value: unknown, known: string[], child: (key: string, value: unknown) => unknown = (_, v) => v): unknown {
    if (!isPlainObject(value)) return value;
    return Object.fromEntries(Object.entries(value).map(([key, v]) => {
        const name = canonicalKey(known, key) ?? key;
        return [name, child(name, v)];
    }));
}

/** `pdf` with recognized keys spelled canonically; unknown keys and property names stay as typed. */
export function canonicalPdfKeys(pdf: unknown): unknown {
    return respell(pdf, TOP_KEYS, (key, value) => {
        if (key !== 'header' && key !== 'footer') return value;
        return respell(value, BAND_KEYS, (name, items) =>
            name === 'items' && Array.isArray(items) ? items.map(item => respell(item, ITEM_KEYS)) : items);
    });
}

function allBlocks(lines: string[]): MetadataCommentBlock[] {
    const blocks: MetadataCommentBlock[] = [];
    for (let i = 0; i < lines.length; i++) {
        const block = findMetadataCommentBlock(lines, i);
        if (block?.line === i) blocks.push(block);
    }
    return blocks;
}

function hasPdf(block: MetadataCommentBlock): boolean {
    return block.data ? has(block.data, 'pdf') : /"pdf"\s*:/.test(block.rawJson);
}

function settingPaths(pdf: unknown): { path: string; id: string }[] {
    return Object.entries(pdfCommentExportValues(canonicalPdfKeys(pdf))).flatMap(([key, value]) => {
        if (key !== 'header' && key !== 'footer' && key !== 'properties') return [{ path: key, id: key }];
        return Object.keys(value as object).map(sub => ({
            path: `${key}.${sub}`,
            id: `${key}.${key === 'properties' ? sub.toLowerCase() : sub}`,
        }));
    });
}

/** The document's `pdf` comments in order, leaving out the app-generated metadata footer. */
export function listPdfComments(lines: string[]): PdfComment[] {
    const footer = findMetadataFooter(lines);
    const footerLines = [footer.fileInfo?.line, footer.uiOverrides?.line];
    const blocks = allBlocks(lines).filter(hasPdf);

    // Footer comments still override when they carry `pdf`, as the export merges them.
    const winners = new Map<string, number>();
    const settings = blocks.map(block => settingPaths(block.data?.pdf));
    blocks.forEach((block, i) => settings[i].forEach(s => winners.set(s.id, block.line)));

    return blocks.map((block, i) => ({
        line: block.line,
        endLine: block.endLine,
        data: block.data,
        pdf: canonicalPdfKeys(block.data?.pdf),
        malformed: !isPlainObject(block.data?.pdf),
        settings: settings[i].map(({ path, id }) => ({
            path,
            overriddenBy: winners.get(id) === block.line ? null : winners.get(id)!,
        })),
    })).filter(comment => !footerLines.includes(comment.line));
}

/** Drops an empty `pdf` object, along with empty `header`, `footer`, and `properties`. */
function prunePdf(pdf: Record<string, unknown>): Record<string, unknown> | undefined {
    const out = Object.fromEntries(Object.entries(pdf).filter(([key, value]) =>
        value !== undefined && !(['header', 'footer', 'properties'].includes(key)
            && isPlainObject(value) && Object.keys(value).length === 0)));
    return Object.keys(out).length ? out : undefined;
}

/** `next` in `original`'s key order, keeping what `keep` says the caller couldn't have meant to remove. */
function overlay(
    original: Record<string, unknown>,
    next: Record<string, unknown>,
    keep: (key: string, value: unknown) => boolean,
): Record<string, unknown> {
    const out: Record<string, unknown> = {};
    for (const [key, value] of Object.entries(original)) {
        if (next[key] !== undefined) out[key] = next[key];
        else if (!has(next, key) && keep(key, value)) out[key] = value;
    }
    for (const [key, value] of Object.entries(next))
        if (!has(out, key)) out[key] = value;
    return out;
}

/** What the form can't show survives an edit: unknown keys, and malformed containers `next` leaves unset. */
function preserveUnrecognized(original: unknown, next: Record<string, unknown>): Record<string, unknown> {
    if (!isPlainObject(original)) return next;
    const merged = overlay(original, next, (key, value) =>
        key === 'header' || key === 'footer' || key === 'properties'
            ? !isPlainObject(value)
            : !PDF_SETTING_KEYS.some(s => s.key === key));

    for (const key of ['header', 'footer']) {
        const before = original[key];
        if (!isPlainObject(before) || (merged[key] !== undefined && !isPlainObject(merged[key]))) continue;
        const nested = overlay(before, (merged[key] ?? {}) as Record<string, unknown>, (name, value) =>
            name === 'items' ? !Array.isArray(value) : !BAND_KEYS.includes(name));
        if (Object.keys(nested).length) merged[key] = nested;
    }
    return merged;
}

/** The comment's text around the JSON is kept, as are line breaks and the written form of unchanged values. */
function rewrite(lines: string[], block: MetadataCommentBlock, data: MetadataCommentData): string[] {
    const first = lines[block.line];
    const open = first.indexOf('<!--');
    const last = lines[block.endLine];
    const close = last.indexOf('-->', block.endLine === block.line ? open + 4 : 0);
    const prefix = first.slice(0, open);
    const suffix = last.slice(close + 3);

    if (!hasMetadataContent(data)) {
        const bare = /^\s*['"]$/.test(prefix) && ['', prefix.trim()].includes(suffix.trim());
        return bare ? [] : [prefix + suffix];
    }
    const fragments = lines.slice(block.line, block.endLine + 1);
    fragments[fragments.length - 1] = last.slice(0, close);
    fragments[0] = fragments[0].slice(open + 4);
    const json = fragments.map((f, i) => i < fragments.length - 1 ? f.replace(/_\s*$/, '') : f).join('\n');

    const out = `${prefix}<!--${escapeCommentJson(spliceJson(json, data))}-->`.split('\n')
        // A line holding only `_` would not continue.
        .filter(line => line.trim() !== '');
    return out.map((line, i) => i < out.length - 1 ? `${line.trimEnd()} _` : line + suffix);
}

/**
 * Replace the `pdf` value of the comment `ref` names with `pdf`, keeping its other keys and any
 * unrecognized `pdf`, band, or property entries. Item keys are the caller's to carry over.
 */
export function planPdfCommentEdit(lines: string[], ref: PdfCommentRef, pdf: object): PdfEditPlan {
    const footer = findMetadataFooter(lines);
    const candidates = allBlocks(lines).filter(b =>
        hasPdf(b) && b.line !== footer.fileInfo?.line && b.line !== footer.uiOverrides?.line);

    const atLine = candidates.find(b => b.line === ref.line);
    if (ref.data === null) return { status: atLine && !atLine.data ? 'malformed' : 'changed' };

    const expected = JSON.stringify(ref.data);
    const matches = candidates.filter(b => JSON.stringify(b.data) === expected);
    const block = atLine && matches.includes(atLine) ? atLine : matches[0];
    if (!block) return { status: 'changed' };
    if (block !== atLine && matches.length > 1) return { status: 'ambiguous' };

    const data: MetadataCommentData = { ...block.data };
    const original = canonicalPdfKeys(data.pdf);
    const next = prunePdf(preserveUnrecognized(original, canonicalPdfKeys(pdf) as Record<string, unknown>));
    if (JSON.stringify(next) === JSON.stringify(original)) return { status: 'ok', edits: [], line: block.line };
    if (next) data.pdf = next;
    else delete data.pdf;

    return {
        status: 'ok',
        line: block.line,
        edits: [{ line: block.line, endLine: block.endLine, lines: rewrite(lines, block, data), isNew: false }],
    };
}

/** True when the line after this one continues its statement, per ExpressionParser.Parse. */
function continuesStatement(line: string): boolean {
    const text = line.trimEnd();
    if (text.endsWith(' _')) return true;
    if (text === '' || !';|&@:({['.includes(text[text.length - 1])) return false;
    let quote = '';
    for (const c of text) {
        if (quote) { if (c === quote) quote = ''; }
        else if (c === "'" || c === '"') quote = c;
    }
    return quote === '';
}

/** Opening line of the multi-line `#def` whose body holds an insert above `line`, else `line`. */
function outOfMacroBody(lines: string[], line: number): number {
    let open = -1;
    for (let i = 0; i < line; i++) {
        const text = lines[i].trim();
        if (/^#end\s+def\b/i.test(text)) open = -1;
        else if (/^#def\s/i.test(text) && !text.replace(/\([^)]*\)/, '').includes('=')) open = i;
    }
    return open < 0 ? line : open;
}

/** Opening and closing lines of each HTML comment, `<style>`, and `<script>`; unclosed ones are skipped. */
function rawTextSpans(lines: string[], blocks: MetadataCommentBlock[]): { start: number; end: number }[] {
    const text = lines.map((line, i) => blocks.some(b => b.line <= i && i <= b.endLine) ? '' : line).join('\n');
    const lineAt = (offset: number) => text.slice(0, offset).split('\n').length - 1;
    return [...text.matchAll(/<!--[\s\S]*?-->|<(style|script)(?=[\s/>]|$)[\s\S]*?<\/\1(?![\w-])/gi)]
        .map(m => ({ start: lineAt(m.index), end: lineAt(m.index + m[0].length) }));
}

const DESCRIPTION_KEYS = ['desc', 'paramTypes', 'paramDesc', 'returnType'];

/** A description comment attaches across blank lines only, so nothing may be put below it. */
function aboveDescription(lines: string[], blocks: MetadataCommentBlock[], line: number): number {
    let above = line - 1;
    while (above >= 0 && lines[above].trim() === '') above--;
    const block = blocks.find(b => b.endLine === above);
    if (!block?.data || !DESCRIPTION_KEYS.some(key => has(block.data!, key))) return line;

    let below = line;
    while (below < lines.length && lines[below].trim() === '') below++;
    if (below >= lines.length || blocks.some(b => b.line === below)) return line;
    return block.line;
}

/**
 * Where a new `pdf` comment goes for a cursor on 0-based `activeLine`: above it, or further up
 * out of a continued statement, a macro body, an HTML comment, a `<style>` or `<script>` element, a description's
 * definition, or the footer.
 */
export function findPdfInsertLine(lines: string[], activeLine: number): number {
    // A trailing newline's empty line is the end of the document.
    const end = lines[lines.length - 1] === '' ? lines.length - 1 : lines.length;
    let line = Number.isFinite(activeLine) ? Math.min(Math.max(Math.trunc(activeLine), 0), end) : 0;

    const footer = findMetadataFooter(lines);
    const footerStart = footer.anchor ?? (footer.uiOverrides ?? footer.fileInfo)?.line;
    if (footerStart !== undefined) line = Math.min(line, footerStart);

    const blocks = allBlocks(lines);
    const spans = rawTextSpans(lines, blocks);
    for (let previous = -1; previous !== line;) {
        previous = line;
        while (line > 0 && continuesStatement(lines[line - 1])) line--;
        line = blocks.find(b => b.line < line && line <= b.endLine)?.line ?? line;
        line = outOfMacroBody(lines, line);
        line = spans.find(s => s.start < line && line <= s.end)?.start ?? line;
        line = aboveDescription(lines, blocks, line);
    }
    return line;
}

/** A new `pdf` comment above {@link findPdfInsertLine}; no edits when `pdf` is empty. */
export function planPdfCommentInsert(lines: string[], activeLine: number, pdf: object): PdfInsertPlan {
    const line = findPdfInsertLine(lines, activeLine);
    const value = prunePdf(canonicalPdfKeys(pdf) as Record<string, unknown>);
    if (!value) return { edits: [], line };
    const indent = lines[line]?.match(/^[ \t]*/)?.[0] ?? '';
    const text = serializeMetadataComment({ pdf: value }, indent).split('\n');
    return { line, edits: [{ line, endLine: line, lines: text, isNew: true }] };
}
