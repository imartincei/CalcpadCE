import { findPdfInsertLine } from './pdf-comment';
import { buildSourceDefinitionResolver, scanSourceDefinitions } from '../text/source-definitions';
import {
    findMetadataCommentBlock,
    hasMetadataContent,
    serializeMetadataComment,
    settingsDirectiveOnLine,
    type MetadataCommentBlock,
    type MetadataCommentData,
    type MetadataLayout,
    type SettingsValues,
} from '../text/metadata-comment';
import { findUiDirectiveBlock, type UiDirectiveData } from '../text/ui-directive';

/** What the form was filled from, so a write can tell its target from another line. */
export interface MetadataBinding {
    data: MetadataCommentData | null;
    rawJson: string;
    settings?: SettingsValues;
    uiTail?: string;
    /** The definition the form is for, and the text of the line it was bound to. */
    defName?: string | null;
    lineText?: string;
}

export interface MetadataApplyMessage {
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
    bound?: MetadataBinding;
}

function sorted(value: unknown): string {
    return JSON.stringify(value, (_key, v) => v && typeof v === 'object' && !Array.isArray(v)
        ? Object.fromEntries(Object.entries(v).sort(([a], [b]) => a < b ? -1 : a > b ? 1 : 0))
        : v);
}

/** A comment's identity apart from `pdf`, which the PDF section rewrites on its own. */
function commentKey(block: { data: MetadataCommentData | null; rawJson: string }): string {
    if (!block.data) return `raw:${block.rawJson}`;
    const { pdf: _pdf, ...rest } = block.data;
    return sorted(rest);
}

const settingsKey = (settings: SettingsValues | undefined) =>
    sorted(Object.fromEntries(Object.entries(settings ?? {}).map(([k, v]) => [k, String(v)])));

function isPdfOnly(data: MetadataCommentData | null): boolean {
    return !!data && Object.keys(data).join() === 'pdf';
}

/** Where a new comment goes: `line` while nothing moved, else a safe line, or null when unclear. */
function newCommentLine(lines: string[], line: number, { defName, lineText }: MetadataBinding): number | null {
    const unmoved = lineText !== undefined && lines[line] === lineText;
    const all = lines.map((_, i) => i);
    if (defName) {
        const resolve = buildSourceDefinitionResolver(lines);
        const starts = (i: number) => resolve(i)?.line === i && resolve(i)?.name === defName;
        if (unmoved && starts(line)) return line;
        const named = all.filter(starts);
        const same = named.filter(i => lines[i] === lineText);
        return same.length === 1 ? same[0] : named.length === 1 ? named[0] : null;
    }
    if (unmoved) return line;
    const same = lineText?.trim() ? all.filter(i => lines[i] === lineText) : [];
    return findPdfInsertLine(lines, same.length === 1 ? same[0] : line);
}

/** `block` as it reads back once `data` is written, for the form's next Apply. */
export function writtenMetadataBlock(
    block: MetadataCommentBlock,
    data: MetadataCommentData,
    settings: SettingsValues,
): MetadataCommentBlock {
    const written = hasMetadataContent(data)
        ? findMetadataCommentBlock(serializeMetadataComment(data).split('\n'), 0)
        : null;
    return { ...block, settings, data: written?.data ?? null, rawJson: written?.rawJson ?? '', isNew: !written };
}

/** The match at `line`, else the only one in the document. */
function locate<T>(lines: string[], line: number | null | undefined, match: (index: number) => T | null): T | null {
    const at = line === null || line === undefined ? null : match(line);
    if (at) return at;
    const all = lines.map((_, i) => match(i)).filter((found): found is NonNullable<typeof found> => found !== null);
    return all.length === 1 ? all[0] : null;
}

/** Whether `block`, from the cursor, is the comment `bound` was filled from. */
export function isSameMetadataTarget(bound: MetadataCommentBlock, block: MetadataCommentBlock): boolean {
    const name = block.context?.defName;
    if (name && bound.context?.defName) return name === bound.context.defName;
    if (bound.isNew || block.isNew) return !!bound.isNew && !!block.isNew && block.line === bound.line;
    // `{}` is what every pdf-only comment reads as, so it also has to stay put.
    const key = commentKey(bound);
    return commentKey(block) === key && (key !== '{}' || block.line === bound.line);
}

/**
 * `msg` retargeted at `lines` as they are now, carrying the comment's current `pdf`.
 * Null when something it would overwrite is no longer there.
 */
export function resolveMetadataApply(lines: string[], msg: MetadataApplyMessage): MetadataApplyMessage | null {
    const bound = msg.bound;
    if (!bound) return null;
    const out: MetadataApplyMessage = { ...msg, data: { ...msg.data } };
    delete out.data.pdf;

    if (!msg.isNew) {
        const key = commentKey(bound);
        const match = (i: number) => {
            const block = findMetadataCommentBlock(lines, i);
            return block?.line === i && commentKey(block) === key ? block : null;
        };
        let block = key === '{}' ? match(msg.line) : locate(lines, msg.line, match);
        if (!block && key === '{}') {
            // A moved pdf-only comment has no identity beyond being the only one.
            const moved = lines.map((_, i) => match(i)).filter(found => found && isPdfOnly(found.data));
            if (moved.length > 1) return null;
            block = moved[0] ?? null;
        }
        if (block) {
            Object.assign(out, {
                line: block.line, endLine: block.endLine, indent: block.indent,
                trailingQuote: block.trailingQuote, layout: block.layout,
            });
            if (block.data && Object.prototype.hasOwnProperty.call(block.data, 'pdf'))
                out.data.pdf = block.data.pdf;
        } else if (key === '{}' || commentKey({ data: msg.data, rawJson: '' }) === key) {
            // Gone with its only key, or left as it was: add what's new, else write nothing.
            out.isNew = true;
            if (key !== '{}') out.data = {};
        } else {
            return null;
        }
    }

    const before = settingsKey(bound.settings);
    const unchanged = !!msg.settings && settingsKey(msg.settings) === before;
    if (msg.settings && (msg.settingsLine != null || before !== '{}')) {
        const directive = locate(lines, msg.settingsLine, i => {
            const found = settingsDirectiveOnLine(lines, i);
            return found?.line === i && settingsKey(found.settings) === before ? found : null;
        });
        if (directive) {
            Object.assign(out, {
                settingsLine: directive.line, settingsEndLine: directive.endLine, settingsLayout: directive.layout,
            });
        } else if (unchanged) {
            out.settings = undefined;
        } else if (msg.settingsLine != null) {
            return null;
        }
    }

    if (msg.ui && typeof msg.uiLine === 'number') {
        // Input values sync into the assignment, so the variable identifies the line.
        const variable = (text: string) => scanSourceDefinitions([text]).get(0)?.name;
        const name = variable(`#UI${bound.uiTail}`);
        const found = locate(lines, msg.uiLine, i => {
            const block = findUiDirectiveBlock(lines, i);
            return block && (name ? variable(lines[i]) === name : block.tail === bound.uiTail) ? { line: i } : null;
        });
        if (!found) return null;
        out.uiLine = found.line;
    }

    if (out.isNew) {
        const line = newCommentLine(lines, msg.line, bound);
        const inserts = hasMetadataContent(out.data)
            || (out.settingsLine == null && !!out.settings && Object.keys(out.settings).length > 0);
        if (line === null && inserts) return null;
        if (line !== null) Object.assign(out, { line, endLine: line, indent: lines[line]?.match(/^[ \t]*/)?.[0] ?? '' });
    }
    return out;
}
