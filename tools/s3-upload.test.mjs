import assert from 'node:assert/strict';
import { test } from 'node:test';
import { register } from '../Calcpad.Web/frontend/calcpad-frontend/node_modules/tsx/dist/esm/api/index.mjs';

register();
const src = '../Calcpad.Web/frontend/calcpad-frontend/src/services/';
const { normalizeS3Url, s3ImagePath, uploadS3Image, uploadToS3 } = await import(src + 's3.ts');
const { readFileInfo, stampFileInfo, writeFileInfo } = await import(src + 'file-info.ts');

const info = { baseId: 'base', id: 'new-id', version: 3, updatedBy: 'server-user', updatedAt: '2030-01-02T00:00:00Z' };
const stamp = { userName: 'ann', programVersion: '1.0', fileName: '/x/beam.cpd' };
const fileInfo = text => readFileInfo(text.split('\n'));

/** Uploads `doc.text`, running `edit` while the request is in flight. */
async function upload(doc, { key = 'beam.cpd', edit, status = 200, apply, sourceFilePath, module } = {}) {
    let sent;
    const reply = await uploadToS3(
        async request => {
            sent = request.content;
            edit?.();
            return { status, data: status === 200 ? { info } : { error: 'conflict' } };
        },
        { bucket: 'b', key, content: doc.text, sourceFilePath, module },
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

test('a checked-out file uploaded under another key keeps its own footer', async () => {
    const before = stampFileInfo(null, stamp);
    const doc = { text: writeFileInfo('a = 1', before) };
    const text = doc.text;
    const { reply, sent } = await upload(doc, { key: 'other.cpd', sourceFilePath: '/d/CalcpadCE/s3-checkouts/s/u/b/beam.cpd' });
    assert.equal(doc.text, text);
    assert.equal(reply.data.stamped, true);
    assert.notEqual(fileInfo(sent).baseId, before.baseId);
    assert.notEqual(fileInfo(sent).id, before.id);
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

test('a path for a pasted image is completed', () => {
    const path = input => s3ImagePath(input, 'p-1.png');
    assert.deepEqual(['', 'figs/', ' figs/a ', 'v1.2/a', 'a.JPG', '/top/a.svg'].map(path),
        ['p-1.png', 'figs/p-1.png', 'figs/a.png', 'v1.2/a.png', 'a.JPG', '/top/a.svg']);
});

/** Pastes an image over scripted answers, and lists what was sent and asked. */
async function paste(answers, { paths = [], choice = null, askFirst = false } = {}) {
    const log = [];
    const src = await uploadS3Image({
        send: async ({ path, data, replace }) => {
            log.push([path, data, replace]);
            const [status, reply] = answers.shift();
            return { status, data: reply };
        },
        askPath: async (path, error) => {
            log.push(['ask', path, error]);
            return paths.shift() ?? null;
        },
        askReplace: async () => choice,
    }, '/w/a.cpd', { data: new Uint8Array([1, 2, 3]), filename: 'p.png' }, askFirst);
    return { src, log };
}

test('a pasted image is sent as base64', async () => {
    assert.deepEqual(await paste([[200, { src: './images/p.png' }]]),
        { src: './images/p.png', log: [['images/p.png', 'AQID', undefined]] });
    const asked = await paste([[200, { src: '/x' }]], { askFirst: true, paths: ['figs/a'] });
    assert.deepEqual(asked.log, [['ask', 'images/p.png', undefined], ['figs/a.png', 'AQID', undefined]]);
    assert.deepEqual(await paste([[401, { error: 'Not signed in.' }]]),
        { src: null, log: [['images/p.png', 'AQID', undefined], ['ask', 'images/p.png', 'Not signed in.']] });
});

test('a pasted image whose name is taken replaces the old one, or gets another name', async () => {
    const taken = [409, { code: 'exists', error: 'x', current: { id: 'old', version: 1 } }];
    const replaced = await paste([taken, [200, { src: './images/p.png' }]], { choice: 'replace' });
    assert.deepEqual([replaced.src, replaced.log[1][2]], ['./images/p.png', 'old']);
    const renamed = await paste([taken, [200, { src: './b.png' }]], { choice: 'rename', paths: ['b.png'] });
    assert.match(renamed.log[1][2], /already exists/);
    assert.deepEqual([renamed.src, renamed.log[2]], ['./b.png', ['b.png', 'AQID', undefined]]);
    assert.equal((await paste([taken])).src, null);
});

test('a module version submitted from a checked-out file keeps the ids it is based on', async () => {
    const text = writeFileInfo('a = 1', { ...info, version: '3' });
    const sourceFilePath = '/w/s3-checkouts/lib/beam.cpd';
    const { sent } = await upload({ text }, { sourceFilePath, module: true });
    assert.equal(fileInfo(sent).id, 'new-id');
    assert.notEqual(fileInfo((await upload({ text }, { sourceFilePath })).sent).id, 'new-id');
});
