import assert from 'node:assert/strict';
import { test } from 'node:test';
import { register } from '../Calcpad.Web/frontend/calcpad-frontend/node_modules/tsx/dist/esm/api/index.mjs';

register();
const src = '../Calcpad.Web/frontend/calcpad-frontend/src/services/';
const { normalizeS3Url, uploadToS3 } = await import(src + 's3.ts');
const { readFileInfo, stampFileInfo, writeFileInfo } = await import(src + 'file-info.ts');

const info = { baseId: 'base', id: 'new-id', version: 3, updatedBy: 'server-user', updatedAt: '2030-01-02T00:00:00Z' };
const stamp = { userName: 'ann', programVersion: '1.0', fileName: '/x/beam.cpd' };
const fileInfo = text => readFileInfo(text.split('\n'));

/** Uploads `doc.text`, running `edit` while the request is in flight. */
async function upload(doc, { key = 'beam.cpd', edit, status = 200, apply } = {}) {
    let sent;
    const reply = await uploadToS3(
        async request => {
            sent = request.content;
            edit?.();
            return { status, data: status === 200 ? { info } : { error: 'conflict' } };
        },
        { bucket: 'b', key, content: doc.text },
        stamp,
        {
            text: () => doc.text,
            apply: apply ?? (edits => {
                const lines = doc.text.split('\n');
                for (const e of [...edits].sort((a, b) => b.line - a.line))
                    lines.splice(e.line, e.isNew ? 0 : e.endLine - e.line + 1, ...e.lines);
                doc.text = lines.join('\n');
                return true;
            }),
        },
    );
    return { reply, sent };
}

test('text typed during the upload is kept, and only the footer changes', async () => {
    const doc = { text: 'a = 1' };
    const { reply, sent } = await upload(doc, { edit: () => { doc.text = 'a = 1\nb = 2'; } });
    assert.equal(reply.data.stamped, true);
    assert.ok(doc.text.startsWith('a = 1\nb = 2\n'));
    const written = fileInfo(doc.text);
    assert.deepEqual(
        [written.baseId, written.id, written.version, written.lastUpdatedBy, written.lastUpdatedAt],
        ['base', 'new-id', '3', 'server-user', info.updatedAt]);
    assert.equal(written.createdAt, fileInfo(sent).createdAt);
});

test('a file with no footer is uploaded and stamped with what a first save fills', async () => {
    const doc = { text: 'a = 1' };
    const { sent } = await upload(doc);
    for (const text of [sent, doc.text]) {
        const written = fileInfo(text);
        assert.equal(written.author, 'ann');
        assert.equal(written.title, 'beam');
        assert.ok(written.createdAt && written.baseId && written.id);
    }
});

test('blank fields are filled and existing ones are kept', async () => {
    const existing = { ...stampFileInfo(null, stamp), author: '', title: 'Mine', createdAt: '2000-01-01T00:00:00Z' };
    const doc = { text: writeFileInfo('a = 1', existing) };
    await upload(doc);
    const written = fileInfo(doc.text);
    assert.deepEqual([written.author, written.title, written.createdAt], ['ann', 'Mine', existing.createdAt]);
});

test('other files and failed uploads are left alone', async () => {
    const data = { text: '1,2' };
    assert.equal((await upload(data, { key: 'loads.csv' })).sent, '1,2');
    assert.equal(data.text, '1,2');

    const doc = { text: 'a = 1' };
    const { reply } = await upload(doc, { status: 409 });
    assert.equal(reply.status, 409);
    assert.equal(doc.text, 'a = 1');
});

test('a compiled file is only uploaded to a .cpdz key', async () => {
    const send = key => uploadToS3(
        async () => ({ status: 409, data: null }),
        { bucket: 'b', key, content: 'a = 1', sourceFilePath: '/x/beam.CPDZ' },
        stamp,
        { text: () => 'a = 1', apply: () => true },
    );
    const refused = await send('beam.cpd');
    assert.equal(refused.status, 400);
    assert.match(refused.data.error, /\.cpdz/);
    assert.equal((await send('beam.cpdz')).status, 409);
});

test('a stamp that cannot be applied is reported', async () => {
    const { reply } = await upload({ text: 'a = 1' }, { apply: async () => false });
    assert.equal(reply.data.stamped, false);
});

test('file info gets ids without a global crypto', () => {
    const original = Object.getOwnPropertyDescriptor(globalThis, 'crypto');
    Object.defineProperty(globalThis, 'crypto', { value: undefined, configurable: true });
    try {
        assert.match(stampFileInfo(null, stamp).id, /^[0-9a-f]{8}-[0-9a-f]{4}-4[0-9a-f]{3}-[89ab][0-9a-f]{3}-[0-9a-f]{12}$/);
    } finally {
        Object.defineProperty(globalThis, 'crypto', original);
    }
});

test('S3 URLs compare the way the server normalizes them', () => {
    assert.equal(normalizeS3Url(' HTTPS://Example.com:443/s3// '), 'https://example.com/s3/');
    assert.equal(normalizeS3Url('https://example.com/s3?x=1'), 'https://example.com/s3/');
    assert.equal(normalizeS3Url('ftp://example.com'), null);
    assert.equal(normalizeS3Url(''), null);
});
