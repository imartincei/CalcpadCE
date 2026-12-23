import assert from 'node:assert/strict';
import { test } from 'node:test';
import { register } from '../Calcpad.Web/frontend/calcpad-frontend/node_modules/tsx/dist/esm/api/index.mjs';

register();
const src = '../Calcpad.Web/frontend/calcpad-frontend/src';
const { listPdfComments, planPdfCommentEdit, planPdfCommentInsert, findPdfInsertLine } = await import(`${src}/services/pdf-comment.ts`);
const { pdfSettingsFromDocument, serializeMetadataComment, serializeSettingsDirective, findMetadataCommentBlock } = await import(`${src}/text/metadata-comment.ts`);
const { resolveEffectivePdfSettings, resolveStoredPdfSettings, validatePdfSettings, starterPdfBand, PDF_BAND_KEYS, PDF_BAND_DEFAULTS } = await import(`${src}/types/pdf-settings.ts`);
const { applyLineEdits, toRangeEdits, findMetadataFooter } = await import(`${src}/services/metadata-footer.ts`);
const { writeFileInfo, readFileInfo, stampFileInfoText } = await import(`${src}/services/file-info.ts`);

const comment = data => `'<!--${JSON.stringify(data)}-->`;
const split = text => text.split(/\r?\n/);

function edit(text, index, pdf) {
    const lines = split(text);
    const found = listPdfComments(lines)[index];
    const plan = planPdfCommentEdit(lines, found, pdf);
    assert.equal(plan.status, 'ok');
    return applyLineEdits(text, plan.edits);
}

function insert(text, line, pdf = { format: 'A4' }) {
    const plan = planPdfCommentInsert(split(text), line, pdf);
    return applyLineEdits(text, plan.edits);
}

const NEW = comment({ pdf: { format: 'A4' } });

// ── Merging ────────────────────────────────────────────────

test('unique settings are kept and the later comment wins, at both levels', () => {
    const lines = [
        comment({ pdf: { format: 'A4', orientation: 'portrait', header: { paddingTop: '10pt', items: [{ text: 'a' }, { text: 'b' }] }, properties: { client: 'A', jobNo: '1' } } }),
        comment({ desc: 'x', pdf: { orientation: 'landscape', header: { paddingLeft: '5pt', items: [{ text: 'c' }] }, footer: { style: 'f' }, properties: { Client: 'B' } } }),
    ];
    assert.deepEqual(pdfSettingsFromDocument(lines), {
        format: 'A4',
        orientation: 'landscape',
        header: { paddingTop: '10pt', paddingLeft: '5pt', items: [{ text: 'c' }] },
        properties: { Client: 'B', jobNo: '1' },
        footer: { style: 'f' },
    });
});

test('existing keys merge as they did', () => {
    const lines = [comment({ pdf: { format: 'A4', unknown: { a: 1 } } }), comment({ pdf: { unknown: { b: 2 }, format: null } })];
    assert.deepEqual(pdfSettingsFromDocument(lines), { format: null, unknown: { b: 2 } });
});

test('malformed shapes are dropped from the export and left in the document', () => {
    const good = comment({ pdf: { header: { paddingTop: '1cm', items: [{ text: 'keep' }] } } });
    const bad = comment({ pdf: { header: 'x', footer: null, properties: [1] } });
    const worse = comment({ pdf: { header: { items: 'x', paddingTop: null, style: 3 }, footer: { items: [null, 'x', { text: 5, wrap: 'no', x: 10, Position: 'right' }] } } });
    assert.deepEqual(pdfSettingsFromDocument([good, bad, worse]), {
        header: { paddingTop: '1cm', items: [{ text: 'keep' }] },
        footer: { items: [{ position: 'right' }] },
    });
    assert.deepEqual(pdfSettingsFromDocument([comment({ pdf: { properties: { n: 3, b: false, o: {}, a: [], z: null } } })]), { properties: { n: '3', b: 'false', z: '' } });
    assert.deepEqual(pdfSettingsFromDocument([comment({ pdf: 'x' }), comment({ pdf: [1] }), "'<!--{bad-->", comment({ pdf: null })]), {});
});

test('__proto__ cannot reach the merged object', () => {
    const merged = pdfSettingsFromDocument([`'<!--{"pdf":{"__proto__":{"format":"A4"},"properties":{"__proto__":"x"},"header":{"__proto__":{"items":[]}}}}-->`]);
    assert.equal(merged.format, undefined);
    assert.equal(merged.header.items, undefined);
    assert.equal(Object.getPrototypeOf(merged.properties), Object.prototype);
});

// ── Effective settings ─────────────────────────────────────

const info = { title: 'T', project: 'P', author: 'A', createdAt: '2026-01-01T00:00:00Z', lastUpdatedBy: '', lastUpdatedAt: '', reviewedBy: '', reviewedAt: '', programVersion: '8' };

test('requests without a custom band are unchanged', () => {
    for (const pdf of [{}, { format: 'A4' }, { header: { paddingTop: '1cm' } }, { properties: { a: 'b' } }]) {
        const before = { ...resolveStoredPdfSettings({}), ...pdf, documentTitle: 'T' };
        assert.equal(JSON.stringify(resolveEffectivePdfSettings({}, pdf, 'T', { info, fileName: 'a.cpd' })), JSON.stringify(before));
    }
});

test('a custom band sends file details, which win over same-named properties', () => {
    const out = resolveEffectivePdfSettings({}, { header: { items: [] }, properties: { Project: 'mine', PAGE: '9', client: 'ACME' } }, 'Title', { info, fileName: 'a.cpd' });
    assert.deepEqual(out.properties, {
        client: 'ACME', title: 'Title', project: 'P', author: 'A', createdAt: info.createdAt, lastUpdatedBy: '', lastUpdatedAt: '',
        reviewedBy: '', reviewedAt: '', programVersion: '8', fileName: 'a.cpd',
    });
    assert.equal(resolveEffectivePdfSettings({}, { footer: { items: [] } }, 'n').properties.project, '');
});

// ── Escaping ───────────────────────────────────────────────

test("apostrophes and --> are escaped, and read back unchanged", () => {
    const data = { desc: "Client's --> a --!> b", pdf: { properties: { "o": "' \\' -->" } } };
    const line = serializeMetadataComment(data, '', "'");
    assert.equal(line.slice(1, -1).includes("'"), false);
    assert.equal(line.indexOf('-->'), line.length - 4);
    assert.equal(line.includes('--!>'), false);
    assert.deepEqual(findMetadataCommentBlock([line], 0).data, data);
});

test('output without either is unchanged, and #settings is not escaped', () => {
    const data = { desc: 'a -> b_ <b>', pdf: { format: 'A4' } };
    assert.equal(serializeMetadataComment(data), comment(data));
    assert.equal(serializeSettingsDirective({ a: "'" }), '#settings {"a":"\'"}');
});

test("a footer value with an apostrophe survives a save", () => {
    const saved = writeFileInfo('a = 1\n', { ...info, author: "O'Brien" });
    assert.match(saved, /O\\u0027Brien/);
    assert.equal(readFileInfo(split(saved)).author, "O'Brien");
    const stamp = { userName: "O'Brien", programVersion: '8', fileName: 'a.cpd', now: new Date(0) };
    const once = stampFileInfoText(saved, stamp);
    assert.equal(stampFileInfoText(once, stamp), once);
});

// ── Listing ────────────────────────────────────────────────

test('comments are listed with what later ones override', () => {
    const lines = [
        `  '<!--{"desc":"d","pdf":{"format":"A4","header":{"paddingTop":"1cm","items":[]},"properties":{"a":"1"}}}-->`,
        'x = 1',
        `'<!--{"desc":"two", _`,
        `"pdf":{"header":{"items":[]},"properties":{"A":"2"}}}-->`,
        comment({ pdf: 'oops' }),
        `'<!--{"pdf":{"format":}}-->`,
        comment({ pdf: { format: 'A3' } }),
    ];
    const list = listPdfComments(lines);
    assert.deepEqual(list.map(c => [c.line, c.endLine, c.malformed]), [[0, 0, false], [2, 3, false], [4, 4, true], [5, 5, true], [6, 6, false]]);
    assert.deepEqual(list[0].settings, [
        { path: 'format', overriddenBy: 6 },
        { path: 'header.paddingTop', overriddenBy: null },
        { path: 'header.items', overriddenBy: 2 },
        { path: 'properties.a', overriddenBy: 2 },
    ]);
});

test('the metadata footer is not listed', () => {
    const text = writeFileInfo(`${NEW}\nx = 1\n`, info);
    const lines = split(text);
    lines[lines.length - 1] = comment({ fileInfo: info, pdf: { format: 'A3' } });
    const list = listPdfComments(lines);
    assert.deepEqual(list.map(c => c.line), [0]);
    assert.equal(list[0].settings[0].overriddenBy, lines.length - 1);
});

// ── Editing ────────────────────────────────────────────────

test('an edit replaces only pdf, keeping other keys, unknown keys, and indentation', () => {
    const text = [
        'a = 1',
        `\t'<!--{"desc":"d","pdf":{"format":"A4","future":1,"header":{"later":true,"paddingTop":"1cm","items":[{"text":"a","extra":2}]}},"zzz":[1]}-->'`,
        'b = 2',
    ].join('\r\n');
    const next = edit(text, 0, { format: 'A3', header: { items: [{ text: 'b', extra: 2 }] } });
    assert.equal(next, [
        'a = 1',
        `\t'<!--{"desc":"d","pdf":{"format":"A3","future":1,"header":{"later":true,"items":[{"text":"b","extra":2}]}},"zzz":[1]}-->'`,
        'b = 2',
    ].join('\r\n'));
});

test('malformed values survive an edit that does not set them', () => {
    const text = comment({ pdf: { header: 'x', footer: { items: 'y', paddingTop: 4 }, properties: { keep: {}, gone: 'g' } } });
    const next = edit(text, 0, { format: 'A4' });
    assert.deepEqual(findMetadataCommentBlock([next], 0).data.pdf,
        { header: 'x', footer: { items: 'y' }, format: 'A4' });
    const fixed = edit(next, 0, { format: 'A4', header: { items: [] }, footer: { items: [] } });
    assert.deepEqual(findMetadataCommentBlock([fixed], 0).data.pdf.header, { items: [] });
});

test('a multi-line comment keeps its layout', () => {
    const text = [`  '<!--{"desc":"d", _`, `    "pdf":{"format":"A4"}, _`, `    "LintIgnore":[]}-->`].join('\n');
    assert.equal(edit(text, 0, { format: 'A3' }), text.replace('A4', 'A3'));
    assert.equal(edit(text, 0, {}), [`  '<!--{"desc":"d", _`, `    "LintIgnore":[]}-->`].join('\n'));
});

test('text beside the comment and a double-quote opener are kept', () => {
    const text = `"Title <!--{"pdf":{"format":"A4"}}--> after`;
    assert.equal(edit(text, 0, { format: 'A3' }), text.replace('A4', 'A3'));
    assert.equal(edit(text, 0, {}), '"Title  after');
});

test('an emptied pdf drops the key, or the whole comment', () => {
    assert.equal(edit(comment({ desc: 'd', pdf: { format: 'A4' } }), 0, {}), comment({ desc: 'd' }));
    const text = `a = 1\n  ${NEW}'\nb = 2`;
    assert.equal(edit(text, 0, { header: {}, properties: {} }), 'a = 1\nb = 2');
});

test('an unchanged value makes no edit', () => {
    const lines = [`'<!--{ "pdf": {"format": "A4"} }-->`];
    assert.deepEqual(planPdfCommentEdit(lines, listPdfComments(lines)[0], { format: 'A4' }).edits, []);
});

test('an edit finds a moved comment and refuses a changed or ambiguous one', () => {
    const ref = listPdfComments([NEW])[0];
    const moved = ['a = 1', NEW];
    assert.equal(planPdfCommentEdit(moved, ref, { format: 'A3' }).line, 1);
    assert.equal(planPdfCommentEdit([comment({ pdf: { format: 'A5' } })], ref, {}).status, 'changed');
    assert.equal(planPdfCommentEdit(['a = 1'], ref, {}).status, 'changed');
    assert.equal(planPdfCommentEdit(['a = 1', NEW, NEW], ref, {}).status, 'ambiguous');
    assert.equal(planPdfCommentEdit([NEW, NEW], ref, {}).line, 0);
    const broken = [`'<!--{"pdf":}-->`];
    assert.equal(planPdfCommentEdit(broken, listPdfComments(broken)[0], {}).status, 'malformed');
});

test('hand-written key casing is listed canonically and replaced, not duplicated', () => {
    const text = comment({ desc: 'd', pdf: {
        MarginTop: '2cm', Extra: 1, Properties: { Client: 'x' },
        Header: { PaddingTop: '1cm', Later: 2, Items: [{ Text: 'a', Custom: 3 }] },
    } });
    const [listed] = listPdfComments([text]);
    assert.deepEqual(listed.pdf, {
        marginTop: '2cm', Extra: 1, properties: { Client: 'x' },
        header: { paddingTop: '1cm', Later: 2, items: [{ text: 'a', Custom: 3 }] },
    });
    assert.equal(listed.data.pdf.MarginTop, '2cm');
    assert.deepEqual(listed.settings.map(s => s.path), ['marginTop', 'Extra', 'properties.Client', 'header.paddingTop', 'header.items']);
    assert.deepEqual(planPdfCommentEdit([text], listed, structuredClone(listed.pdf)).edits, []);

    const form = structuredClone(listed.pdf);
    form.header.items[0].text = 'b';
    delete form.marginTop;
    const [after] = listPdfComments([edit(text, 0, form)]);
    assert.deepEqual(after.data.pdf, {
        Extra: 1, properties: { Client: 'x' },
        header: { paddingTop: '1cm', Later: 2, items: [{ text: 'b', Custom: 3 }] },
    });
});

test('two spellings of a key collapse to the later one', () => {
    const text = comment({ pdf: { header: { items: [] }, Header: { items: [{ text: 'b' }] } } });
    const [listed] = listPdfComments([text]);
    assert.deepEqual(listed.pdf, { header: { items: [{ text: 'b' }] } });
    assert.deepEqual(planPdfCommentEdit([text], listed, listed.pdf).edits, []);
    assert.equal(edit(text, 0, { header: { items: [] } }), comment({ pdf: { header: { items: [] } } }));
});

test('band margins are unknown keys: not exported or checked, but preserved', () => {
    const pdf = { marginTop: '1in', header: { marginTop: 'nonsense', items: [] } };
    assert.deepEqual(pdfSettingsFromDocument([comment({ pdf })]), { marginTop: '1in', header: { items: [] } });
    assert.deepEqual(validatePdfSettings(pdf), []);
    const next = edit(comment({ pdf }), 0, { marginTop: '1in', header: { paddingTop: '2pt', items: [] } });
    assert.equal(findMetadataCommentBlock([next], 0).data.pdf.header.marginTop, 'nonsense');
    assert.equal(PDF_BAND_DEFAULTS.header.paddingTop, '20pt');
    assert.equal(PDF_BAND_DEFAULTS.footer.paddingBottom, '20pt');
    assert.equal(PDF_BAND_KEYS.some(k => k.key.startsWith('margin')), false);
});

test('entries the form shows stay cleared, and hidden ones stay', () => {
    const pdf = { header: { paddingTop: 4, later: 1, items: [] }, footer: { items: 'y', style: 7 }, properties: { keep: {}, n: null } };
    const next = edit(comment({ pdf }), 0, { header: { items: [] } });
    assert.deepEqual(findMetadataCommentBlock([next], 0).data.pdf, { header: { later: 1, items: [] }, footer: { items: 'y' } });
    const supplied = edit(comment({ pdf: { header: 'x', footer: { items: 'y' }, properties: 'z' } }), 0,
        { header: { items: [] }, footer: { items: [] }, properties: { a: '1' } });
    assert.deepEqual(findMetadataCommentBlock([supplied], 0).data.pdf,
        { header: { items: [] }, footer: { items: [] }, properties: { a: '1' } });
});

/** Joins lines as CalcpadCE does, failing on a line it would not continue. */
function calcpadJson(text) {
    const lines = split(text);
    for (const line of lines.slice(0, -1)) assert.match(line.trimEnd(), /\S _$/, line);
    const joined = lines.map((l, i) => i < lines.length - 1 ? l.trim().slice(0, -2) : l.trim()).join('');
    assert.equal(joined.slice(1).includes("'"), false, 'apostrophe ends the comment');
    return JSON.parse(joined.slice(joined.indexOf('<!--') + 4, joined.indexOf('-->')));
}

const EXAMPLE = [
    `'<!--{"pdf": { _`,
    `  "format": "A4", "marginTop": "2.5cm", _`,
    `  "properties": {"client": "ACME", "jobNo": "24-017"}, _`,
    `  "header": {"style": "hdr", "paddingBottom": "4pt", "items": [ _`,
    `    {"text": "{{project}} - Job {{jobNo}} for {{client}}", "position": "left", "style": "hdr-title", "maxWidth": "60%"}, _`,
    `    {"text": "{{date:yyyy-MM-dd}}", "position": "right"}, _`,
    `    {"text": "DRAFT", "position": "absolute", "x": "50%", "y": "0.3in", "align": "center"} _`,
    `  ]}, _`,
    `  "footer": {"items": [{"text": "Page {{page}} of {{pages}}", "position": "right"}]} _`,
    `}}-->`,
].join('\n');

function editExample(change, text = EXAMPLE) {
    const pdf = structuredClone(listPdfComments(split(text))[0].pdf);
    change(pdf);
    const next = edit(text, 0, pdf);
    assert.deepEqual(calcpadJson(next).pdf, pdf);
    assert.deepEqual(listPdfComments(split(next))[0].pdf, pdf);
    return next;
}

test('a changed value leaves the other lines of a multi-line comment as written', () => {
    assert.equal(editExample(p => { p.header.paddingBottom = '6pt'; }), EXAMPLE.replace('"4pt"', '"6pt"'));
    assert.equal(editExample(p => { p.header.items[1].text = "Bob's -->"; }),
        EXAMPLE.replace('{{date:yyyy-MM-dd}}', 'Bob\\u0027s --\\u003e'));
});

test('added, removed, and moved entries keep a multi-line comment readable', () => {
    const lines = split(EXAMPLE);
    const removed = editExample(p => { p.header.items.splice(1, 1); });
    assert.deepEqual(split(removed), lines.filter((_, i) => i !== 5));
    const last = editExample(p => { p.header.items.pop(); });
    assert.equal(split(last).length, lines.length - 1);
    const added = editExample(p => { p.header.items.push({ text: 'new', position: 'middle' }); });
    assert.equal(split(added).length, lines.length + 1);
    assert.equal(split(added)[7], '    {"text":"new","position":"middle"} _');
    const moved = editExample(p => { p.header.items.reverse(); });
    assert.deepEqual([4, 6].map(i => split(moved)[i].trim().slice(0, 16)), ['{"text": "DRAFT"', '{"text": "{{proj']);
    editExample(p => { delete p.format; delete p.marginTop; delete p.footer; });
    editExample(p => { delete p.properties; p.lineColor = '#000000'; });
    editExample(p => { p.header.items = []; p.footer.items.push({ text: 'b' }); });
});

test('a large value added to a multi-line comment is broken over lines', () => {
    const text = [`'<!--{"desc":"d", _`, `"pdf":{"format":"A4"}}-->`].join('\n');
    const items = [1, 2].map(n => ({ text: `a rather long header text number ${n}`, position: 'left', wrap: false }));
    const next = editExample(p => { p.header = { items }; }, text);
    assert.ok(split(next).every(line => line.length <= 100), next);
    assert.ok(split(next).length >= 4);
});

test('a single-line comment stays single-line', () => {
    const next = edit(comment({ desc: 'd', pdf: { format: 'A4' } }), 0,
        { format: 'A4', header: { items: [1, 2, 3].map(n => ({ text: `a rather long header text number ${n}` })) } });
    assert.equal(split(next).length, 1);
});

// ── Inserting ──────────────────────────────────────────────

test('a new comment goes above the active line with its indentation and line endings', () => {
    assert.equal(insert('a = 1\r\n  b = 2\r\n', 1), `a = 1\r\n  ${NEW}\r\n  b = 2\r\n`);
    assert.equal(insert('', 0), `${NEW}\n`);
    assert.equal(insert('a = 1', 99), `a = 1\n${NEW}`);
    assert.equal(insert('a = 1\n', 99), `a = 1\n${NEW}\n`);
    assert.equal(insert('a = 1', -4), `${NEW}\na = 1`);
    assert.equal(insert('a = 1', NaN), `${NEW}\na = 1`);
    assert.deepEqual(planPdfCommentInsert(['a'], 0, { header: {} }).edits, []);
    const plan = planPdfCommentInsert(['a'], 1, { format: 'A4' });
    assert.equal(toRangeEdits(plan.edits, 1, () => 1, '\r\n')[0].text, `\r\n${NEW}`);
});

test('the insert line moves out of continued statements', () => {
    assert.equal(findPdfInsertLine(['a = 1', 'b = 2 + _', '3 + _', '4'], 3), 1);
    assert.equal(findPdfInsertLine(['f(x; _', 'y) = 1'], 1), 0);
    assert.equal(findPdfInsertLine(['a = [1; 2;', '3]'], 1), 0);
    assert.equal(findPdfInsertLine(["'text:", 'b = 1'], 1), 1);
    assert.equal(findPdfInsertLine(['a = 1 _'], 1), 0);
    assert.equal(findPdfInsertLine([`'<!--{"desc":"d", _`, `"LintIgnore":[]}-->`, 'x'], 1), 0);
});

test('the insert line stays above a description and its definition', () => {
    const desc = comment({ desc: 'd' });
    for (const next of ['x = 1', '#const x = 1', '#def m$(a$) = a$', "'Area' A = 2", "#UI x = 1"])
        assert.equal(findPdfInsertLine(['a', desc, next], 2), 1, next);
    assert.equal(findPdfInsertLine(['a', desc, '', 'f(x) = x'], 3), 1);
    assert.equal(findPdfInsertLine(['a', desc, '', 'f(x) = x'], 2), 1);
    assert.equal(findPdfInsertLine([`'<!--{"paramTypes":[], _`, '"desc":"d"}-->', 'x = 1'], 2), 0);
    assert.equal(findPdfInsertLine([desc, comment({ pdf: {} }), 'x = 1'], 2), 2);
    assert.equal(findPdfInsertLine([comment({ LintIgnore: [] }), 'x = 1'], 1), 1);
    assert.equal(findPdfInsertLine([desc], 1), 1);
});

test('the insert line leaves a macro body', () => {
    const lines = [comment({ desc: 'd' }), '#def m$(a$)', 'x = a$', '#end def', 'y'];
    for (const at of [2, 3]) assert.equal(findPdfInsertLine(lines, at), 0);
    assert.equal(findPdfInsertLine(lines, 4), 4);
    assert.equal(findPdfInsertLine(['#def m$ = 1', 'x'], 1), 1);
});

test('the insert line leaves a multi-line style or script element', () => {
    for (const tag of ['style', 'script']) {
        const lines = ['a', `'<${tag}>`, "'.hdr { color: red }", "'", `'</${tag}>`, 'b'];
        for (const at of [2, 3, 4]) assert.equal(findPdfInsertLine(lines, at), 1, `${tag} ${at}`);
        for (const at of [1, 5]) assert.equal(findPdfInsertLine(lines, at), at);
    }
    assert.equal(findPdfInsertLine(["'<STYLE type=\"text/css\">", "'p {}", "'</Style >", 'b'], 2), 0);
    assert.equal(findPdfInsertLine(["'<style> _", '.a {} _', '</style>', 'b'], 2), 0);
    assert.equal(findPdfInsertLine(["'<style", "'media=\"print\">", "'</style>"], 1), 0);
});

test('one-line, unclosed, and commented-out elements do not move the insert line', () => {
    assert.equal(findPdfInsertLine(["'<style>p {}</style>", 'b'], 1), 1);
    assert.equal(findPdfInsertLine(["'<style>", "'p {}", 'b'], 2), 2);
    assert.equal(findPdfInsertLine(["'<!-- <style> -->", 'b', "'</style>"], 2), 2);
    assert.equal(findPdfInsertLine([comment({ desc: '<style>' }), "'x", "'</style>"], 2), 2);
    assert.equal(findPdfInsertLine(["'<script>", "'<style>", "'p {}", "'</style>"], 3), 1);
    assert.equal(findPdfInsertLine(["'<style></style><style>", "'p {}", "'</style>"], 1), 0);
});

test('the insert line leaves a multi-line HTML comment', () => {
    assert.equal(findPdfInsertLine(["'<!--", "'x", "'-->", 'a'], 1), 0);
    assert.equal(findPdfInsertLine(['a', "'<!-- note", "'<style>", "'-->", 'b'], 3), 1);
    assert.equal(findPdfInsertLine(["'<style>", "'<!--", "'p {}", "'-->", "'</style>"], 2), 0);
    assert.equal(findPdfInsertLine(["'<!--", "'x", 'a'], 2), 2);
});

test('leaving an element combines with the other moves', () => {
    const style = ["'<style>", "'p {}", "'</style>"];
    assert.equal(findPdfInsertLine([comment({ desc: 'd' }), ...style], 2), 0);
    assert.equal(findPdfInsertLine(['a = 1 + _', "2 '<style>", "'p {}", "'</style>"], 3), 0);
    assert.equal(findPdfInsertLine(['#def m$', ...style, '#end def'], 3), 0);
    const lines = split(writeFileInfo([...style, ''].join('\n'), info));
    assert.equal(findPdfInsertLine(lines, 99), findMetadataFooter(lines).anchor);
    assert.equal(findPdfInsertLine(lines, 1), 0);
});

test('the metadata footer is left untouched', () => {
    const text = writeFileInfo('a = 1\n', info);
    const lines = split(text);
    const { anchor } = findMetadataFooter(lines);
    for (const at of [anchor, anchor + 1, 99]) {
        const next = insert(text, at);
        assert.equal(next, ['a = 1', NEW, ...lines.slice(anchor)].join('\n'));
    }
});

// ── Catalogs ───────────────────────────────────────────────

test('starter bands follow the built-in switches', () => {
    assert.deepEqual(starterPdfBand('header').items.map(i => [i.text, i.position]), [['{{title}}', 'left'], ['{{date}}', 'right']]);
    assert.deepEqual(starterPdfBand('header', { showTitle: false, showDate: false }).items, []);
    assert.deepEqual(starterPdfBand('footer').items, [{ text: 'Page {{page}} of {{pages}}', position: 'right' }]);
    assert.deepEqual(starterPdfBand('footer', { showPageNumbers: false }).items, []);
});

test('validation reports errors by path', () => {
    const errors = validatePdfSettings({
        format: 'a4',
        lineColor: 'red',
        showDate: 'yes',
        properties: { Page: '1', 'a{b': '1', o: {}, 'job no': 2 },
        header: { style: 'ok 1bad', paddingTop: '50%', items: [{ position: 'Absolute', x: '50%', maxWidth: '-1pt', wrap: 'no' }, 3] },
        footer: { items: [{ text: '{{ date : HH:mm }} {{JOB NO}} {{other}} {{nope}}', position: 'top' }] },
    }, ['other']);
    assert.deepEqual(errors.map(e => e.path).sort(), [
        'footer.items[0].position', 'footer.items[0].text', 'header.items[0].maxWidth', 'header.items[0].wrap', 'header.items[0].y',
        'header.items[1]', 'header.paddingTop', 'header.style', 'lineColor', 'properties.Page', 'properties.a{b', 'properties.o', 'showDate',
    ]);
    assert.deepEqual(validatePdfSettings({ header: { items: [{ position: 'absolute', x: null, y: null }] } }).map(e => e.path),
        ['header.items[0].x', 'header.items[0].y']);
    assert.deepEqual(validatePdfSettings({ header: 'x' }).map(e => e.path), ['header']);
    assert.deepEqual(validatePdfSettings({ header: null, format: null, properties: { a: null }, footer: { paddingTop: null, items: null } }), []);
    assert.deepEqual(validatePdfSettings({ header: { items: [{ x: '1in', style: 'a -b _c' }] }, unknown: 1 }), []);
});
