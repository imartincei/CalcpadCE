import assert from 'node:assert/strict';
import { test } from 'node:test';
import { register } from '../Calcpad.Web/frontend/calcpad-frontend/node_modules/tsx/dist/esm/api/index.mjs';

register();
const src = '../Calcpad.Web/frontend/calcpad-frontend/src';
const draft = await import(`${src}/vue/pdf-draft.ts`);
const { resolveMetadataApply, isSameMetadataTarget, writtenMetadataBlock } = await import(`${src}/services/metadata-apply.ts`);
const { listPdfComments, planPdfCommentEdit } = await import(`${src}/services/pdf-comment.ts`);
const { findMetadataCommentBlock, computeMetadataBlock } = await import(`${src}/text/metadata-comment.ts`);
const { buildSourceDefinitionResolver } = await import(`${src}/text/source-definitions.ts`);

const comment = data => `'<!--${JSON.stringify(data)}-->`;
const bind = (lines, line, extra = {}) => {
    const block = findMetadataCommentBlock(lines, line);
    return { data: block.data, rawJson: block.rawJson, settings: {}, lineText: lines[line], ...extra };
};
const request = (lines, line, data, extra = {}) =>
    ({ line, endLine: line, data, isNew: false, settings: {}, settingsLine: null, bound: bind(lines, line), ...extra });

// ── pdf-draft ──────────────────────────────────────────────

test('a draft round-trips its comment and ignores key order', () => {
    const [found] = listPdfComments([comment({ pdf: { format: 'A4', mystery: 1, properties: { a: 1 } } })]);
    const form = draft.newPdfDraft(found);
    assert.deepEqual(draft.draftPdf(form), { format: 'A4', mystery: 1, properties: { a: 1 } });
    assert.equal(draft.draftState(form), form.baseline);
    assert.equal(draft.stableJson({ b: 1, a: 2 }), draft.stableJson({ a: 2, b: 1 }));
});

test('a parked draft is only dropped for its own comment', () => {
    const lines = [comment({ pdf: { format: 'A4' } }), 'a = 1', comment({ pdf: { format: 'A3' } })];
    const comments = listPdfComments(lines);
    const form = draft.newPdfDraft(comments[0]);
    form.pdf.format = 'A3';
    assert.equal(draft.isDraftApplied(form, comments), false);
    form.pdf.format = 'A4';
    assert.equal(draft.isDraftApplied(form, comments), true);
});

test('property rows flag missing, duplicate, and reserved names', () => {
    const errors = draft.propertyRowErrors([
        { name: '', value: 'x' }, { name: 'a', value: '1' }, { name: 'A', value: '2' },
        { name: 'page', value: '' }, { name: 'ok', value: '' },
    ]);
    assert.deepEqual([...errors.keys()], [0, 1, 2, 3]);
});

test('each option in a "must be one of" message is translated', () => {
    const t = (key, params) => params
        ? key.replace(/\{(\w+)\}/g, (_, name) => params[name]) : `<${key}>`;
    assert.equal(draft.translatePdfError('Position must be one of: Left, Right', t),
        '<Position> must be one of: <Left><, ><Right>');
});

// ── Fields and Settings Apply ──────────────────────────────

test('Apply takes pdf from the document, present or absent', () => {
    const stale = { desc: 'new', pdf: { format: 'A4' } };
    const before = [comment({ desc: 'd', pdf: { format: 'A4' } }), 'a = 1'];

    const removed = resolveMetadataApply([comment({ desc: 'd' }), 'a = 1'], request(before, 0, stale));
    assert.deepEqual(removed.data, { desc: 'new' });

    const changed = resolveMetadataApply([comment({ desc: 'd', pdf: { format: 'A3' } })], request(before, 0, stale));
    assert.deepEqual(changed.data, { desc: 'new', pdf: { format: 'A3' } });
});

test('Apply follows its comment when a line is inserted above', () => {
    const before = [comment({ LintIgnore: ['CPD-1'] }), 'a = 1'];
    const after = [comment({ pdf: { format: 'A4' } }), ...before];
    const out = resolveMetadataApply(after, request(before, 0, { LintIgnore: [] }));
    assert.equal(out.line, 1);
    assert.equal(out.data.pdf, undefined);
});

test('Apply refuses a line that is no longer its comment, and duplicates it cannot tell apart', () => {
    const before = [comment({ desc: 'd' })];
    assert.equal(resolveMetadataApply(['a = 1'], request(before, 0, { desc: 'new' })), null);
    const twice = ['a = 1', comment({ desc: 'd' }), comment({ desc: 'd' })];
    assert.equal(resolveMetadataApply(twice, request(before, 0, { desc: 'new' })), null);
});

test('an untouched comment that has gone is not written back', () => {
    const before = [comment({ desc: 'd' })];
    const out = resolveMetadataApply(['a = 1'], request(before, 0, { desc: 'd' }));
    assert.equal(out.isNew, true);
    assert.deepEqual(out.data, {});
});

test('a comment whose only key was pdf takes new keys as a new comment', () => {
    const before = [comment({ pdf: { format: 'A4' } }), 'a = 1'];
    const out = resolveMetadataApply(['a = 1'], request(before, 0, { desc: 'new', pdf: { format: 'A4' } }));
    assert.equal(out.isNew, true);
    assert.deepEqual(out.data, { desc: 'new' });
});

test('#settings and #UI lines are followed, or refused', () => {
    const before = ['#settings {"precision":2}', '#UI a = 1'];
    const after = ["'new", ...before];
    const msg = {
        line: 0, data: {}, isNew: true, settings: { precision: '3' }, settingsLine: 0, ui: { type: 'entry' }, uiLine: 1,
        bound: { data: null, rawJson: '', settings: { precision: 2 }, uiTail: ' a = 1' },
    };
    const out = resolveMetadataApply(after, msg);
    assert.equal(out.settingsLine, 1);
    assert.equal(out.uiLine, 2);
    assert.equal(resolveMetadataApply(['x = 1', '#UI a = 1'], msg), null);
    assert.equal(resolveMetadataApply([before[0], 'x = 1'], msg), null);
});

test('the form only reanchors onto its own comment', () => {
    const block = (lines, line) => findMetadataCommentBlock(lines, line);
    const bound = block([comment({ LintIgnore: [] })], 0);
    const after = [comment({ pdf: { format: 'A4' } }), comment({ LintIgnore: [] })];
    assert.equal(isSameMetadataTarget(bound, block(after, 0)), false);
    assert.equal(isSameMetadataTarget(bound, block(after, 1)), true);
});

// ── Positions for new comments ─────────────────────────────

const PDF_ONLY = comment({ pdf: { format: 'A4' } });
const lint = { LintIgnore: [] };
/** A request from the form as the cursor would have bound it on `line`. */
const fromCursor = (lines, line, data, extra = {}) => {
    const block = computeMetadataBlock(lines, line, buildSourceDefinitionResolver(lines));
    return {
        line: block.line, endLine: block.endLine, isNew: !!block.isNew, data, settings: {}, settingsLine: null,
        bound: {
            data: block.isNew ? null : block.data, rawJson: block.rawJson, settings: block.settings,
            defName: block.context.defName, lineText: block.lineText,
        },
        ...extra,
    };
};

test('a pdf-only comment that moved is retargeted, not duplicated', () => {
    const msg = fromCursor(['z = 1', PDF_ONLY, 'a = 1'], 1, lint);
    const out = resolveMetadataApply(['z = 1 + _', '2', PDF_ONLY, 'a = 1'], msg);
    assert.equal(out.isNew, false);
    assert.equal(out.line, 2);
});

test('several moved pdf-only comments are refused', () => {
    const msg = fromCursor(['z = 1', PDF_ONLY, 'a = 1'], 1, lint);
    assert.equal(resolveMetadataApply(['y = 0', 'z = 1', PDF_ONLY, PDF_ONLY, 'a = 1'], msg), null);
});

test('a removed pdf-only comment is replaced at a safe line', () => {
    const msg = fromCursor(['z = 1', PDF_ONLY, 'q'], 1, lint);
    const out = resolveMetadataApply(['z = 1 + _', '2', 'q'], msg);
    assert.equal(out.isNew, true);
    assert.equal(out.line, 0);
});

test('a new comment follows its definition by name, or is refused', () => {
    const msg = fromCursor(['z = 1', 'a = 2'], 1, { desc: 'about a' });
    assert.equal(resolveMetadataApply(['z = 1', 'a = 2'], msg).line, 1);
    assert.equal(resolveMetadataApply(['z = 1 + _', '2', 'a = 2'], msg).line, 2);
    assert.equal(resolveMetadataApply(['b = 0', 'z = 1', 'a = 2'], msg).line, 2);
    assert.equal(resolveMetadataApply(['z = 1', 'b = 2'], msg), null);
    assert.equal(resolveMetadataApply(['a = 3', 'z = 1', 'a = 4'], msg), null);
});

test('an unmoved new comment goes exactly where it did', () => {
    // Inside a macro body, where a safe-line search would move it.
    const lines = ['#def m$', 'q', '#end def'];
    assert.equal(resolveMetadataApply(lines, fromCursor(lines, 1, lint)).line, 1);
    const reassigned = ['a = 1', 'a = a + 1'];
    assert.equal(resolveMetadataApply(reassigned, fromCursor(reassigned, 1, { desc: 'd' })).line, 1);
});

test('#UI lines are matched by variable, whatever their value', () => {
    const msg = {
        line: 0, data: {}, isNew: true, settings: {}, settingsLine: null, ui: { type: 'entry' }, uiLine: 0,
        bound: { data: null, rawJson: '', settings: {}, uiTail: ' a = 1' },
    };
    assert.equal(resolveMetadataApply(['#UI a = 25'], msg).uiLine, 0);
    assert.equal(resolveMetadataApply(["'x", '#UI a = 25'], msg).uiLine, 1);
    assert.equal(resolveMetadataApply(['#UI b = 1'], msg), null);
});

test('after an Apply the form is bound to what was really written', () => {
    const lines = [comment({ desc: 'd', tag: null, note: '' }), 'a = 1'];
    const block = findMetadataCommentBlock(lines, 0);
    const written = writtenMetadataBlock(block, { ...block.data, desc: 'new' }, {});
    const after = [comment({ desc: 'new' }), 'a = 1'];
    const out = resolveMetadataApply(after, request(after, 0, { desc: 'newer' }, {
        bound: { data: written.data, rawJson: written.rawJson, settings: {} },
    }));
    assert.equal(out.line, 0);
    assert.equal(writtenMetadataBlock(block, {}, {}).isNew, true);
});

// ── translations ───────────────────────────────────────────

test('every validation message is translated to Chinese in full', async () => {
    const settings = await import(`${src}/types/pdf-settings.ts`);
    const loaded = (await import(`${src}/i18n/messages/zh.ts`)).default;
    const zh = loaded.default ?? loaded;
    assert.ok(zh['Each item must be an object']);
    const t = (key, params = {}) => Object.entries(params)
        .reduce((text, [name, value]) => text.replaceAll(`{${name}}`, () => value), zh[key] ?? key);

    const messages = new Set();
    const collect = (pdf, names) => settings.validatePdfSettings(pdf, names).forEach(e => messages.add(e.message));
    // Wrong types and bad values for every key at each level.
    for (const bad of [5, 'no good!', true, {}]) {
        const all = catalog => Object.fromEntries(catalog.map(s => [s.key, bad]));
        collect({ ...all(settings.PDF_SETTING_KEYS), header: { ...all(settings.PDF_BAND_KEYS), items: [all(settings.PDF_ITEM_KEYS)] } });
    }
    collect(5);
    collect({ properties: 5, header: 5, footer: { items: 5 } });
    collect({ properties: { date: 1, 'a!': 1, b: {} }, header: { items: [5, { position: 'absolute', text: '{{nope}}' }] } });
    const rows = [['', 'v'], ['a', 1], ['A', 2], ['page', 1]].map(([name, value]) => ({ name, value }));
    draft.propertyRowErrors(rows).forEach(message => messages.add(message));

    assert.ok(messages.size > 30, `only ${messages.size} messages`);
    for (const starts of ['Each item', "'pdf' must", 'Date must be true', 'Paper size must be text', 'Unknown field', 'Duplicate name'])
        assert.ok([...messages].some(m => m.startsWith(starts)), starts);

    // Quoted names, paper sizes, literal values, units, and CSS terms stay in English.
    const allowed = /“[^”]*”|'[^']*'|Letter|Legal|Tabloid|Ledger|\b[AB]\d\b|true|false|\bCSS\b|\.NET|#b3b3b3|\d*\.?\d*(cm|mm|in|pt|pc|px)\b|\b[XY](?![a-z])/g;
    for (const message of messages) {
        const translated = draft.translatePdfError(message, t);
        assert.doesNotMatch(translated.replace(allowed, ''), /[A-Za-z]/, `${message} -> ${translated}`);
    }
});

test('object values show as JSON', () => {
    assert.equal(draft.formatPdfValue({ a: 1 }), '{"a":1}');
    assert.equal(draft.formatPdfValue([5]), '[5]');
    assert.equal(draft.formatPdfValue(null), '');
    assert.equal(draft.formatPdfValue(false), 'false');
});

test('a key cleared and retyped keeps its place in the comment', () => {
    const lines = [comment({ pdf: { header: { items: [{ text: 'a', position: 'right', style: 'x' }] } } })];
    const [found] = listPdfComments(lines);
    const form = draft.newPdfDraft(found);
    const [item] = form.pdf.header.items;
    delete item.text;
    item.text = 'b';
    const plan = planPdfCommentEdit(lines, form.ref, draft.draftPdf(form));
    assert.equal(plan.edits[0].lines[0], lines[0].replace('"a"', '"b"'));
});

test('names with message-format characters survive translation', async () => {
    const { createCalcpadI18n } = await import(`${src}/i18n/index.ts`);
    const names = ['a|b', 'a{b}', '{', '}', '{0}', '@', 'a@b', '@:x', 'a:b', "it's", '100%', '%{x}', 'x must be y', 'a\nb'];
    for (const locale of ['en', 'zh']) {
        const { t } = createCalcpadI18n(locale).global;
        const translate = message => draft.translatePdfError(message, t);
        for (const name of names) {
            const rows = [{ name, value: '1' }, { name, value: '2' }];
            const messages = [
                ...draft.propertyRowErrors(rows).values(),
                `Unknown field '${name}'`,
                `'${name}' must be text, a number, or true/false`,
                `'${name}' is a reserved name`,
            ];
            for (const message of messages) {
                const out = translate(message);
                assert.ok(out.includes(name), `${locale}: ${message} -> ${out}`);
                if (locale === 'en') assert.equal(out, message);
                else assert.notEqual(out, message);
            }
        }
    }
});
