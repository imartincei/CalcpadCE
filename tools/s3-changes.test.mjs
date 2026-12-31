import assert from 'node:assert/strict';
import { test } from 'node:test';
import { register } from '../Calcpad.Web/frontend/calcpad-frontend/node_modules/tsx/dist/esm/api/index.mjs';

register();
const { createS3ChangeList } = await import('../Calcpad.Web/frontend/calcpad-frontend/src/services/s3-changes.ts');

const entry = { key: 'a.cpd', sha256: 'x', id: null, baseId: null, version: 0, latest: true };
const list = revision => ({ status: 200, data: { revision, objects: [entry] } });

function follow(...replies) {
    const sent = [];
    const changes = createS3ChangeList(async ifNoneMatch => {
        sent.push(ifNoneMatch);
        return replies.shift();
    });
    return { changes, sent };
}

test('asks conditionally and reports only a change', async () => {
    const { changes, sent } = follow(list('1'), { status: 304, data: null }, list('1'), list('2'));
    const seen = [];
    for (let i = 0; i < 4; i++) seen.push((await changes.refresh()).changed);

    assert.deepEqual(seen, [true, false, false, true]);
    assert.deepEqual(sent, [undefined, '"1"', '"1"', '"1"']);
});

test('a failed or foreign reply keeps the list', async () => {
    const { changes, sent } = follow(list('1'), { status: 502, data: { error: 'down' } }, { status: 200, data: '<html>' }, null);
    await changes.refresh();
    for (let i = 0; i < 2; i++) {
        const result = await changes.refresh();
        assert.equal(result.changed, false);
        assert.deepEqual(result.objects, [entry]);
    }
    assert.equal(await changes.refresh(), null);
    assert.deepEqual(sent, [undefined, '"1"', '"1"', '"1"']);
});
