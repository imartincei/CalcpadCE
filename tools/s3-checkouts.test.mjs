import assert from 'node:assert/strict';
import { readFile } from 'node:fs/promises';
import { test } from 'node:test';
import { register } from '../Calcpad.Web/frontend/calcpad-frontend/node_modules/tsx/dist/esm/api/index.mjs';

register();
const src = '../Calcpad.Web/frontend/calcpad-frontend/src/services/';
const { runS3Action, s3Translator } = await import(src + 's3-checkouts.ts');
const { s3ErrorText } = await import(src + 's3-errors.ts');
const { adoptFileInfo, isSaveAsCopy, takesFileInfo, readFileInfo, stampFileInfo, writeFileInfo } = await import(src + 'file-info.ts');

const ok = data => ({ status: 200, data });
const refuse = (status, code, extra = {}) => ({ status, data: { error: 'server text', code, ...extra } });
const info = { version: 4 };
const sent = ok({ info, uploaded: true, kept: false, lockHeld: false });
const serverVersion = (hash, text = 'server text') =>
    ({ hash, versionId: 'v', version: 7, updatedBy: 'bob', updatedAt: null, text });

/**
 * A host with one working copy, open unless `text` is null. `replies` maps a route to the
 * answers it gives in turn; a function runs while the request is in flight.
 */
function fake({ text = 'a = 1', disk = text ?? 'a = 1', replies = {}, confirms = [], conflicts = [], keepAs = [], saves = true, compiled = false } = {}) {
    const doc = { text, disk, log: [], alerts: [], requests: [], asked: [], frozen: 0 };
    const next = (list, what) => {
        assert.ok(list.length, `unexpected ${what}`);
        return list.shift();
    };
    doc.seen = disk;
    const editor = {
        text: () => doc.text,
        unsaved: () => doc.text !== doc.seen,
        blocked: () => !!doc.blocked,
        async save() {
            doc.log.push('save');
            if (saves) doc.disk = doc.seen = doc.text;
            return saves;
        },
        async close(expected) {
            if (doc.text !== expected) return false;
            doc.log.push('close');
            doc.text = null;
            return true;
        },
        async reload(expected) {
            // VS Code's revert does nothing for a clean custom editor, so that one is re-read directly
            const dirty = doc.text !== doc.seen;
            if (compiled && !dirty) doc.log.push('read');
            else if (doc.text !== expected) return false;
            doc.log.push(doc.frozen ? 'reload' : 'reload unfrozen');
            doc.text = doc.seen = doc.disk;
            return true;
        },
        diverged: () => doc.log.push('diverged'),
        async keep(merge) {
            doc.log.push(doc.frozen ? 'keep' : 'keep unfrozen');
            if (merge) doc.text = merge(doc.text, doc.disk);
            doc.seen = doc.disk;
        },
    };
    doc.host = {
        async send(method, path, body) {
            doc.requests.push({ method, path, body });
            if (path === 'checkouts') return ok({ checkouts: doc.checkouts ?? [] });
            const route = path.split(/[/?]/)[0];
            const reply = next(replies[route] ?? [], `${method} ${path}`);
            return typeof reply === 'function' ? reply(doc) : reply;
        },
        find: () => doc.text === null ? null : editor,
        async open(path) { doc.log.push(`open ${path}`); },
        async whileFrozen(path, task) {
            assert.equal(path, '/w/beam.cpd');
            doc.frozen++;
            try { return await task(); } finally { doc.frozen--; }
        },
        async confirm(title, message) { doc.asked.push(message); return next(confirms, 'question'); },
        async pickKeepAs(name) { doc.asked.push(name); return next(keepAs, 'save dialog'); },
        read: async () => doc.disk,
        async conflict(conflict) { doc.asked.push(conflict); return next(conflicts, 'conflict'); },
        alert: message => doc.alerts.push(message),
    };
    doc.run = (action, extra = {}) =>
        runS3Action(doc.host, { action, bucket: 'b', key: 'beam.cpd', path: '/w/beam.cpd', ...extra });
    doc.routes = () => doc.requests.filter(r => r.path !== 'checkouts').map(r => r.path.split(/[/?]/)[0]);
    return doc;
}

test('check-out opens the copy, and says when it is outdated', async () => {
    const reply = extra => ok({ path: '/w/beam.cpd', existing: false, outdated: false, ...extra });
    const first = fake({ text: null, replies: { checkout: [reply()] } });
    assert.equal((await first.run('checkout')).data.message, 'Checked out beam.cpd.');
    assert.deepEqual(first.log, ['open /w/beam.cpd']);

    const old = fake({ text: null, replies: { checkout: [reply({ existing: true, outdated: true })] } });
    assert.match((await old.run('checkout')).data.message, /newer version/);
});

test('refusals are told apart by code, never by the error text', async () => {
    for (const [code, expected] of [
        ['locked', /checked out by ann since/], ['deleted', /no longer exists/], ['forbidden', /write access/],
        ['unreachable', /can't be reached/], ['missing', /is missing/], ['no_copy', /not checked out/],
    ]) {
        const doc = fake({ replies: { checkin: [refuse(409, code, { lockedBy: 'ann' })] } });
        const { data } = await doc.run('checkin');
        assert.match(data.message, expected);
        assert.equal(data.error, true);
        assert.equal(doc.text, 'a = 1');
    }
});

test('check-in saves first, sends no content, and closes the tab', async () => {
    const doc = fake({ text: 'a = 2', disk: 'a = 1', replies: { checkin: [sent] } });
    assert.equal((await doc.run('checkin')).data.message, 'Checked in beam.cpd as version 4.');
    assert.deepEqual(doc.log, ['save', 'close']);
    assert.deepEqual(doc.requests[0].body, { bucket: 'b', key: 'beam.cpd' });
});

test('nothing is sent when the save fails', async () => {
    for (const action of ['checkin', 'sync', 'upload']) {
        const doc = fake({ text: 'a = 2', disk: 'a = 1', saves: false });
        assert.match((await doc.run(action)).data.message, /was not saved/);
        assert.equal(doc.requests.length, 0);
        assert.equal(doc.text, 'a = 2');
    }
});

test('unapplied forms stop an action', async () => {
    const doc = fake();
    doc.blocked = true;
    for (const action of ['checkin', 'sync', 'cancel'])
        assert.equal((await doc.run(action)).data.error, true);
    assert.equal(doc.requests.length, 0);
});

test('a kept copy stays open', async () => {
    const doc = fake({ replies: { checkin: [ok({ info, uploaded: true, kept: true, lockHeld: true })] } });
    assert.match((await doc.run('checkin')).data.message, /still checked out/);
    assert.equal(doc.text, 'a = 1');
    assert.equal(doc.alerts.length, 1);
});

test('text typed during a check-in keeps the tab, and checks out again', async () => {
    const doc = fake({
        replies: {
            checkin: [d => { d.text = 'a = 3'; return sent; }],
            checkout: [ok({ path: '/w/beam.cpd', existing: false })],
        },
    });
    assert.match((await doc.run('checkin')).data.message, /typed meanwhile is not checked in/);
    assert.equal(doc.text, 'a = 3');
    assert.deepEqual(doc.log, ['keep']);
});

test('a released lock is taken again for a check-in', async () => {
    const doc = fake({
        replies: {
            checkin: [refuse(423, 'not_checked_out'), sent],
            checkout: [ok({ existing: true })],
        },
    });
    await doc.run('checkin');
    assert.deepEqual(doc.routes(), ['checkin', 'checkout', 'checkin']);
});

test('sync keeps the file open with the new footer', async () => {
    const footer = version => writeFileInfo('a = 1', { ...stampFileInfo(null, stamp), version });
    const before = footer('1');
    const after = footer('2');
    const reply = ok({ info, uploaded: true, kept: true, lockHeld: true, replaced: true, changed: false });
    const doc = fake({ text: before, replies: { checkin: [d => { d.disk = after; return reply; }] } });
    assert.match((await doc.run('sync')).data.message, /still checked out/);
    assert.deepEqual(doc.requests[0].body, { bucket: 'b', key: 'beam.cpd', keep: true });
    assert.deepEqual(doc.log, ['reload']);
    assert.equal(doc.text, after);

    const typing = fake({ text: before, replies: {
        checkin: [d => { d.disk = after; d.text = before.replace('a = 1', 'a = 1\nb = 2'); return reply; }],
    } });
    await typing.run('sync');
    assert.deepEqual(typing.log, ['keep']);
    assert.ok(typing.text.startsWith('a = 1\nb = 2\n'));
    assert.equal(readFileInfo(typing.text.split('\n')).version, '2');
});

test('an output taken from the server closes its tab, without a lock', async () => {
    const doc = fake({
        replies: {
            checkin: [refuse(409, 'outdated', { server: serverVersion('one') })],
            resolve: [ok({ replaced: false, lockHeld: false })],
        },
        conflicts: ['theirs'],
    });
    assert.match((await doc.run('upload')).data.message, /server's version of beam\.cpd was kept/);
    assert.deepEqual(doc.log, ['close']);
});

test('keep mine resolves and checks in again, showing a newer conflict again', async () => {
    const doc = fake({
        replies: {
            checkin: [refuse(409, 'outdated', { server: serverVersion('one') }), sent],
            resolve: [refuse(409, 'outdated', { server: serverVersion('two') }), ok({ replaced: false })],
        },
        conflicts: ['mine', 'mine'],
    });
    await doc.run('checkin');
    assert.deepEqual(doc.routes(), ['checkin', 'resolve', 'resolve', 'checkin']);
    assert.deepEqual(doc.requests.filter(r => r.path === 'resolve').map(r => r.body.serverHash), ['one', 'two']);
    assert.equal(doc.asked[0].mine, 'a = 1');
    assert.equal(doc.asked[0].theirs, 'server text');
});

const outdated = text => refuse(409, 'outdated', { server: serverVersion('one', text) });
const takeTheirs = d => { d.disk = 'server text'; return ok({ replaced: true }); };

test('keep theirs reloads the editor', async () => {
    const doc = fake({ replies: { checkin: [outdated('server text')], resolve: [takeTheirs] }, conflicts: ['theirs'] });
    await doc.run('checkin');
    assert.equal(doc.text, 'server text');
    assert.deepEqual(doc.log, ['reload']);
});

test('keep theirs does not replace text typed during the request', async () => {
    const doc = fake({
        replies: { checkin: [outdated('server text')], resolve: [d => { d.text = 'typed'; return takeTheirs(d); }] },
        conflicts: ['theirs'],
    });
    await doc.run('checkin');
    assert.equal(doc.text, 'typed');
    assert.equal(doc.alerts.length, 1);
});

test('keep both asks where to, and a dismissed dialog changes nothing', async () => {
    const doc = fake({
        replies: {
            checkin: [outdated(null)],
            resolve: [refuse(409, 'exists'), ok({ replaced: true, savedAs: '/x/b.cpd' })],
        },
        conflicts: ['both', 'both', 'both'],
        keepAs: [null, '/x/a.cpd', '/x/b.cpd'],
    });
    assert.match((await doc.run('checkin')).data.message, /saved to \/x\/b\.cpd/);
    assert.equal(doc.asked[0].theirs, null);
    assert.equal(doc.requests.at(-1).body.keepAs, '/x/b.cpd');

    const dismissed = fake({ replies: { checkin: [outdated('t')] }, conflicts: [null] });
    assert.match((await dismissed.run('checkin')).data.message, /Nothing was changed/);
    assert.deepEqual(dismissed.routes(), ['checkin']);
});

test('cancel releases an unchanged copy without asking', async () => {
    const doc = fake({ replies: { discard: [ok({ discarded: true })] } });
    await doc.run('cancel');
    assert.deepEqual(doc.log, ['close']);
    assert.equal(doc.asked.length, 0);
});

test('cancel of a changed copy keeps it, throws it away, or goes back', async () => {
    const keep = fake({
        text: 'a = 2', disk: 'a = 1', confirms: ['keep'], keepAs: ['/x/a.cpd'],
        replies: { discard: [ok({ discarded: true, savedAs: '/x/a.cpd' })] },
    });
    await keep.run('cancel');
    assert.deepEqual(keep.log, ['save', 'close']);
    assert.deepEqual(keep.requests[0].body, { bucket: 'b', key: 'beam.cpd', keepAs: '/x/a.cpd' });

    const drop = fake({
        confirms: ['discard'], replies: { discard: [refuse(409, 'changed'), ok({ discarded: true })] },
    });
    await drop.run('cancel');
    assert.deepEqual(drop.requests[1].body, { bucket: 'b', key: 'beam.cpd', force: true });
    assert.deepEqual(drop.log, ['close']);

    const back = fake({ text: 'a = 2', disk: 'a = 1', confirms: [null] });
    await back.run('cancel');
    assert.equal(back.requests.length, 0);
    assert.equal(back.text, 'a = 2');
});

test('an unreachable server releases nothing', async () => {
    const doc = fake({ replies: { discard: [refuse(502, 'unreachable')] } });
    assert.match((await doc.run('cancel')).data.message, /can't be reached/);
    assert.deepEqual(doc.log, []);
});

test('release asks first, and only the own lock is released with own=true', async () => {
    const other = fake({ confirms: ['release'], replies: { remote: [{ status: 204 }] } });
    await other.run('release', { key: 'a b/c.cpd', lockedBy: 'ann' });
    assert.match(other.asked[0], /ann/);
    assert.equal(other.requests[0].path, 'remote/buckets/b/locks/a%20b/c.cpd');

    const own = fake({ confirms: ['release'], replies: { remote: [{ status: 204 }] } });
    await own.run('release');
    assert.match(own.requests[0].path, /\?own=true$/);
});

test('discarding an output needs confirmation and forces', async () => {
    const doc = fake({ confirms: [null, 'discard'], replies: { discard: [ok({ discarded: true })] } });
    await doc.run('discardOutput');
    assert.equal(doc.requests.length, 0);
    await doc.run('discardOutput');
    assert.deepEqual(doc.requests[0].body, { bucket: 'b', key: 'beam.cpd', force: true });
});

test('upload all goes on past refusals, and reports each without dialogs', async () => {
    const doc = fake({ text: null, replies: { checkin: [outdated('t'), refuse(423, 'locked', { lockedBy: 'ann' }), sent] } });
    const { data } = await runS3Action(doc.host, {
        action: 'uploadAll', bucket: '', key: '',
        outputs: ['one.csv', 'two.csv', 'three.csv'].map(key => ({ bucket: 'b', key, path: `/w/${key}` })),
    });
    assert.equal(data.error, true);
    const lines = data.message.split('\n');
    assert.match(lines[0], /^b\/one\.csv: .*newer version/);
    assert.match(lines[1], /ann/);
    assert.match(lines[2], /Uploaded three\.csv as version 4/);
});

test('a check-in mentions the outputs its worksheet wrote', async () => {
    const doc = fake({ replies: { checkin: [sent] } });
    doc.checkouts = [{ kind: 'output', writtenBy: '/w/beam.cpd' }, { kind: 'checkout' }];
    assert.match((await doc.run('checkin')).data.message, /still to be uploaded: 1/);
});

test('an expired session is passed on', async () => {
    const doc = fake({ replies: { checkin: [{ status: 401, data: null }] } });
    assert.equal((await doc.run('checkin')).status, 401);
});

test('messages are translated', () => {
    assert.equal(s3Translator('zh')('Release lock'), '释放锁定');
    assert.equal(s3Translator('en')('Checked out {key}.', { key: 'a' }), 'Checked out a.');
});

const stamp = { userName: 'ann', programVersion: '1.0', fileName: '/x/beam.cpd' };
const ids = i => [i.baseId, i.id, i.version];

test('Save As gives new ids, and an ordinary save keeps them', () => {
    const first = { ...stampFileInfo(null, stamp), version: '5', title: 'Mine' };
    assert.deepEqual(ids(stampFileInfo(first, stamp)), ids(first));
    const copy = stampFileInfo(first, { ...stamp, newIdentity: true });
    assert.notEqual(copy.baseId, first.baseId);
    assert.notEqual(copy.id, first.id);
    assert.deepEqual([copy.version, copy.title, copy.createdAt], ['1', 'Mine', first.createdAt]);
});

test('a Save As is recognized from the open document it came from', () => {
    const info = stampFileInfo(null, stamp);
    const source = writeFileInfo('a = 1', info);
    const otherFile = writeFileInfo('a = 1', stampFileInfo(null, stamp));
    // To a new file, and over another worksheet
    assert.equal(isSaveAsCopy(source, undefined, [source]), true);
    assert.equal(isSaveAsCopy(source, '', [source]), true);
    assert.equal(isSaveAsCopy(source, otherFile, [source]), true);
    // An ordinary save with a copy of the file open
    assert.equal(isSaveAsCopy(source, source, [source]), false);
    // A file stamped by an upload, saved while its S3 copy is open
    assert.equal(isSaveAsCopy(source, 'a = 1', [source]), false);
    // Undo after a sync
    const synced = writeFileInfo('a = 1', { ...info, id: 'next', version: '2' });
    assert.equal(isSaveAsCopy(source, synced, [source]), false);
    // Nothing else holds the id
    assert.equal(isSaveAsCopy(source, '', [otherFile]), false);
    assert.equal(isSaveAsCopy('a = 1', '', [source]), false);
});

test('data files only keep a footer they already have', () => {
    const stamped = writeFileInfo('a', stampFileInfo(null, stamp));
    for (const name of ['/x/a.csv', '/x/a.TSV', '/x/a.txt']) {
        assert.equal(takesFileInfo(name, 'a'), false);
        assert.equal(takesFileInfo(name, stamped), true);
    }
    assert.equal(takesFileInfo('/x/a.cpd', 'a'), true);
});

test('checking out again reloads a saved tab, and leaves an unsaved one alone', async () => {
    const again = () => ({ checkout: [ok({ path: '/w/beam.cpd', existing: false })] });
    for (const compiled of [false, true]) {
        const clean = fake({ compiled, replies: again() });
        clean.disk = 'newer';
        await clean.run('checkout');
        assert.equal(clean.text, 'newer');
        assert.equal(clean.alerts.length, 0);
    }

    const typed = fake({ text: 'a = 2', disk: 'a = 1', replies: again() });
    typed.disk = 'newer';
    await typed.run('checkout');
    assert.equal(typed.text, 'a = 2');
    assert.deepEqual(typed.log, ['diverged', 'open /w/beam.cpd']);
    assert.equal(typed.alerts.length, 1);
});

test('text auto-saved during a check-in comes back after the new check-out', async () => {
    const doc = fake({
        replies: {
            checkin: [d => { d.text = d.disk = d.seen = 'a = 3'; return sent; }],
            // The editor has already followed the server's file
            checkout: [d => { d.text = d.disk = d.seen = 'a = 1'; return ok({ path: '/w/beam.cpd', existing: false }); }],
        },
    });
    await doc.run('checkin');
    assert.equal(doc.text, 'a = 3');
});

test('adopting a footer keeps the text and its title', () => {
    const base = stampFileInfo(null, stamp);
    const mine = writeFileInfo('b = 2', { ...base, title: 'Edited' });
    const disk = writeFileInfo('a = 1', { ...base, id: 'new', version: '9' });
    const merged = adoptFileInfo(mine, disk);
    assert.ok(merged.startsWith('b = 2\n'));
    const written = readFileInfo(merged.split('\n'));
    assert.deepEqual([written.id, written.version, written.title], ['new', '9', 'Edited']);
});

test('a saved copy of a version is opened, and cancelling saves nothing', async () => {
    const doc = fake({ text: null, keepAs: ['/x/beam.cpd'], replies: { copy: [ok({ path: '/x/beam.cpd' })] } });
    assert.equal((await doc.run('copy', { path: undefined, versionId: 'v3' })).data.message, 'Saved a copy of beam.cpd to /x/beam.cpd.');
    assert.deepEqual(doc.asked, ['beam.cpd']);
    assert.deepEqual(doc.requests[0].body, { bucket: 'b', key: 'beam.cpd', id: 'v3', path: '/x/beam.cpd' });
    assert.deepEqual(doc.log, ['open /x/beam.cpd']);

    const cancelled = fake({ text: null, keepAs: [null] });
    await cancelled.run('copy');
    assert.equal(cancelled.requests.length, 0);
});

test('unsaved text in another window stops an action, unless the file is open here too', async () => {
    const other = (doc, held) => { doc.host.elsewhere = async () => ({ unsaved: false, blocked: false, ...held }); };
    for (const action of ['checkin', 'sync', 'upload', 'cancel']) {
        const doc = fake({ text: null });
        other(doc, { unsaved: true });
        assert.match((await doc.run(action)).data.message, /unsaved changes in another window/);
        assert.equal(doc.requests.length, 0);
    }
    const shared = fake({ text: 'a = 2', disk: 'a = 1', replies: { checkin: [sent] } });
    other(shared, { unsaved: true });
    assert.equal((await shared.run('checkin')).data.message, 'Checked in beam.cpd as version 4.');

    const form = fake();
    other(form, { blocked: true });
    assert.match((await form.run('checkin')).data.message, /input form values/);
});

test('the other windows close a file that is gone, and one that kept it is reported', async () => {
    for (const [action, replies] of [
        ['checkin', { checkin: [sent] }],
        ['cancel', { discard: [ok({ discarded: true, savedAs: null })] }],
    ]) {
        for (const closes of [true, false]) {
            const doc = fake({ replies: { ...replies, [Object.keys(replies)[0]]: [...Object.values(replies)[0]] } });
            const closed = [];
            doc.host.closeElsewhere = async (path, expected) => { closed.push([path, expected]); return closes; };
            await doc.run(action);
            assert.deepEqual(closed, [['/w/beam.cpd', 'a = 1']]);
            assert.equal(doc.alerts.length, closes ? 0 : 1);
        }
    }
    const kept = fake({ replies: { checkin: [ok({ info, uploaded: true, kept: true, lockHeld: true })] } });
    kept.host.closeElsewhere = () => assert.fail('the file is still checked out');
    await kept.run('sync');
});

test('an action says when a prompt leaves the file free', async () => {
    const doc = fake({ text: null, replies: { checkin: [outdated('t')] }, conflicts: [null] });
    const waiting = [];
    await runS3Action(doc.host, { action: 'checkin', bucket: 'b', key: 'beam.cpd', path: '/w/beam.cpd' }, w => waiting.push(w));
    assert.deepEqual(waiting, [true, false]);
});

test('every error message of the S3 server is translated', async () => {
    const root = new URL('../Calcpad.Web/', import.meta.url);
    const files = [
        ...['AuthController', 'BucketsController', 'UsersController', 'ObjectsController', 'ObjectsController.Modules']
            .map(f => `s3-server/Calcpad.S3Server/Controllers/${f}.cs`),
        's3-server/Calcpad.S3Server/Services/ObjectService.cs',
        's3-server/Calcpad.S3Server/Services/ObjectService.Modules.cs',
        'backend/Controllers/S3Controller.cs',
    ];
    const source = (await Promise.all(files.map(f => readFile(new URL(f, root), 'utf8')))).join('\n');
    const literal = String.raw`(\$?)"((?:[^"\\]|\\.|(?<=\{[^{}"]*)"[^"]*"(?=[^{}"]*\}))*)"`;
    const starts = String.raw`(?:error = |BadGateway\(|errors\.Add\(|Exception\(\s*|new\()`;
    const messages = [...source.matchAll(new RegExp(starts + literal, 'g'))]
        // Interpolated values become a word, and doubled braces single ones
        .map(([, , text]) => text.replace(/\{\{/g, '\u0001').replace(/\}\}/g, '\u0002')
            .replace(/\{[^{}]*\}/g, 'x').replace(/\u0001/g, '{').replace(/\u0002/g, '}'))
        .filter(text => text.includes(' '));
    assert.ok(messages.length > 40, `found only ${messages.length} messages`);
    const missing = messages.filter(m => s3ErrorText(s3Translator('zh'), m) === m);
    assert.deepEqual(missing, []);

    const lines = 'Line 3: \'a.png\' is not a file in this bucket.\nsomething else';
    assert.equal(s3ErrorText(s3Translator('zh'), lines), '第 3 行：“a.png”不是此存储桶中的文件。\nsomething else');
    assert.equal(s3ErrorText(s3Translator('en'), lines), lines);
});
