import assert from 'node:assert/strict';
import { test } from 'node:test';
import { register as registerCjs } from '../Calcpad.Web/frontend/calcpad-frontend/node_modules/tsx/dist/cjs/api/index.mjs';
import { register as registerEsm } from '../Calcpad.Web/frontend/calcpad-frontend/node_modules/tsx/dist/esm/api/index.mjs';

// Node 22 needs both: calcpad-frontend is a CommonJS package
registerCjs();
registerEsm();
const src = '../Calcpad.Web/frontend/calcpad-frontend/src';
const { serializeMetadataComment, findMetadataCommentBlock } = await import(`${src}/text/metadata-comment.ts`);
const { validatePdfValue } = await import(`${src}/types/pdf-settings.ts`);

const data = { desc: "Beam's span --> here --!> there", "it's": ['a\\\'b', '-->'], pdf: { dateTimeFormat: "HH 'h'" } };
const layout = { segments: [{ indent: '', keys: ['desc'] }, { indent: '  ', keys: ["it's", 'pdf'] }] };

for (const [name, lay, count] of [['single-line', undefined, 1], ['multi-line', layout, 2]]) {
    test(`${name} comments hold no apostrophe or closer in their JSON, and read back the same`, () => {
        const text = serializeMetadataComment(data, '', "'", lay);
        const lines = text.split('\n');
        assert.equal(lines.length, count);
        const json = text.slice("'<!--".length, -"-->'".length);
        assert.doesNotMatch(json, /'|--!?>/);
        assert.deepEqual(findMetadataCommentBlock(lines, 0).data, data);
    });
}

test('output with neither is unchanged', () => {
    const plain = { desc: 'a -- b > c "d"', paramTypes: ['value'] };
    assert.equal(serializeMetadataComment(plain, '  ', "'"), `  '<!--${JSON.stringify(plain)}-->'`);
    assert.equal(
        serializeMetadataComment(plain, '', '', { segments: [{ indent: '', keys: ['desc'] }, { indent: '', keys: ['paramTypes'] }] }),
        `'<!--{"desc":${JSON.stringify(plain.desc)}, _\n"paramTypes":["value"]}-->`);
});

test('pdf enum values ignore case', () => {
    assert.equal(validatePdfValue('orientation', 'Landscape'), null);
    assert.equal(validatePdfValue('format', 'a4'), null);
    assert.equal(validatePdfValue('headerFooterLines', 'BOTH'), null);
    assert.notEqual(validatePdfValue('orientation', 'sideways'), null);
});

test('a `$` is escaped only after a name character', () => {
    const value = { uiOverrides: { 't$:1': 'x_$ a2$ π$ $5 ($) a > b' } };
    const text = serializeMetadataComment(value, '', "'");
    assert.ok(text.includes(String.raw`{"t\u0024:1":"x_\u0024 a2\u0024 π\u0024 $5 ($) a > b"}`), text);
    assert.deepEqual(findMetadataCommentBlock([text], 0).data, value);
});
