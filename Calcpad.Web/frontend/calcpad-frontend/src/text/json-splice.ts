import { isPlainObject } from '../types/catalog';

interface Member {
    /** Whitespace before the key or element, and before the following `,` or close. */
    lead: string;
    trail: string;
    key: string;
    colon: string;
    value: Node;
}

interface Node {
    start: number;
    end: number;
    members?: Member[];
}

/** Longest line a newly written value may make in a multi-line document. */
const WIDTH = 80;

/** Node positions in `text`, which must already be valid JSON. */
function parse(text: string, at: number): Node {
    let i = at;
    const space = () => {
        const from = i;
        while (/\s/.test(text[i])) i++;
        return text.slice(from, i);
    };
    const string = () => {
        for (i++; text[i] !== '"'; i++) if (text[i] === '\\') i++;
        i++;
    };
    const open = text[i];
    if (open === '"') string();
    else if (open !== '{' && open !== '[') while (i < text.length && !/[\s,\]}]/.test(text[i])) i++;
    if (open !== '{' && open !== '[') return { start: at, end: i };

    const close = open === '{' ? '}' : ']';
    const members: Member[] = [];
    i++;
    for (;;) {
        const lead = space();
        if (text[i] === close) break;
        let key = '', colon = '';
        if (open === '{') {
            const from = i;
            string();
            key = JSON.parse(text.slice(from, i));
            const after = i;
            space();
            i++;
            space();
            colon = text.slice(after, i);
        }
        const value = parse(text, i);
        i = value.end;
        members.push({ lead, key, colon, value, trail: space() });
        if (text[i] !== ',') break;
        i++;
    }
    return { start: at, end: i + 1, members };
}

/** JSON with sorted keys, for comparing values. */
function canonical(value: unknown): string {
    return JSON.stringify(value, (_key, v) => isPlainObject(v)
        ? Object.fromEntries(Object.entries(v).sort(([a], [b]) => a < b ? -1 : a > b ? 1 : 0))
        : v);
}

/** `value` as new text: compact, or broken over lines when it wouldn't fit. */
function fresh(value: unknown, multiline: boolean, indent: string): string {
    const compact = JSON.stringify(value);
    const container = Array.isArray(value) || isPlainObject(value);
    if (!multiline || !container || indent.length + compact.length <= WIDTH) return compact;
    const inner = indent + '  ';
    const lines = Array.isArray(value)
        ? value.map(v => fresh(v, multiline, inner))
        : Object.entries(value as object).map(([k, v]) => `${JSON.stringify(k)}:${fresh(v, multiline, inner)}`);
    const [open, close] = Array.isArray(value) ? ['[', ']'] : ['{', '}'];
    return `${open}\n${inner}${lines.join(`,\n${inner}`)}\n${indent}${close}`;
}

/**
 * `text` (valid JSON) rewritten to hold `value`, keeping the written form of everything unchanged.
 * Line breaks are plain `\n`.
 */
export function spliceJson(text: string, value: unknown): string {
    const multiline = text.includes('\n');
    const start = text.length - text.trimStart().length;
    const root = parse(text, start);

    const render = (next: unknown, node: Node | undefined, indent: string): string => {
        if (!node) return fresh(next, multiline, indent);
        const written = text.slice(node.start, node.end);
        if (canonical(JSON.parse(written)) === canonical(next)) return written;
        const array = Array.isArray(next);
        if (!node.members || written[0] !== (array ? '[' : '{') || !(array || isPlainObject(next)))
            return fresh(next, multiline, indent);

        const old = node.members;
        const last = old[old.length - 1];
        const indentOf = (lead: string) => lead.includes('\n') ? lead.slice(lead.lastIndexOf('\n') + 1) : indent;
        let parts: string[];
        let added = false;

        if (array) {
            const items = next as unknown[];
            const used = new Set<Member>();
            const take = (member: Member | undefined) => {
                if (member) used.add(member);
                return member;
            };
            const same = items.map(item => take(old.find(m =>
                !used.has(m) && canonical(JSON.parse(text.slice(m.value.start, m.value.end))) === canonical(item))));
            parts = items.map((item, i) => {
                const source = same[i] ?? (old[i] && !used.has(old[i]) ? take(old[i]) : undefined);
                added ||= !source;
                const lead = (old[i] ?? last)?.lead ?? '';
                const trail = i === items.length - 1 ? last?.trail ?? '' : i < old.length - 1 ? old[i].trail : '';
                return lead + render(item, source?.value, indentOf(lead)) + trail;
            });
        } else {
            // Written keys keep their order, so one cleared and retyped doesn't move.
            const rank = (key: string) => {
                const at = old.findIndex(m => m.key === key);
                return at < 0 ? old.length : at;
            };
            const entries = Object.entries(next as object).filter(([, v]) => v !== undefined)
                .sort(([a], [b]) => rank(a) - rank(b));
            const sources = entries.map(([key]) =>
                old.filter(m => m.key === key).pop()
                ?? old.find(m => m.key.toLowerCase() === key.toLowerCase() && !entries.some(([k]) => k === m.key)));
            parts = entries.map(([key, v], i) => {
                const source = sources[i];
                added ||= !source;
                let lead = (source ?? last)?.lead ?? '';
                // A removed member's line break passes to the one that followed it.
                for (let j = source ? old.indexOf(source) - 1 : -1; j >= 0 && !sources.includes(old[j]) && !lead.includes('\n'); j--)
                    if (old[j].lead.includes('\n')) lead = old[j].lead;
                const trail = i === entries.length - 1 ? last?.trail ?? '' : source && source !== last ? source.trail : '';
                return lead + JSON.stringify(key) + (source?.colon ?? old[0]?.colon ?? ':') + render(v, source?.value, indentOf(lead)) + trail;
            });
        }

        const out = written[0] + parts.join(',') + written[written.length - 1];
        // Don't let additions stretch what was one line.
        return multiline && added && !written.includes('\n') && indent.length + out.length > WIDTH
            ? fresh(next, multiline, indent)
            : out;
    };

    const indent = text.slice(0, root.start).split('\n').pop()!.match(/^\s*/)![0];
    return text.slice(0, root.start) + render(value, root, indent) + text.slice(root.end);
}
