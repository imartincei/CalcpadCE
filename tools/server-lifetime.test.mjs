// Needs a built server: dotnet build Calcpad.Web/backend/Calcpad.Server.csproj
import assert from 'node:assert/strict';
import { spawn } from 'node:child_process';
import { createHash, randomUUID } from 'node:crypto';
import fs from 'node:fs';
import http from 'node:http';
import os from 'node:os';
import path from 'node:path';
import { createInterface } from 'node:readline';
import { after, describe, test } from 'node:test';
import { setTimeout as sleep } from 'node:timers/promises';
import { fileURLToPath } from 'node:url';
import { build as bundleTs } from '../Calcpad.Web/frontend/calcpad-frontend/node_modules/esbuild/lib/main.js';

const root = fileURLToPath(new URL('..', import.meta.url));
const build = path.join(root, 'Calcpad.Web/backend/bin', process.env.CALCPAD_TEST_CONFIG ?? 'Debug', 'net10.0');
const windowScript = path.join(root, 'tools/server-window.mjs');
const headers = token => ({ 'X-Calcpad-Token': token, 'Content-Type': 'application/json' });
const cleanups = [];

const bundleDir = fs.mkdtempSync(path.join(os.tmpdir(), 'calcpad-lifetime-ext-'));
cleanups.push(() => fs.rmSync(bundleDir, { recursive: true, force: true }));
const bundle = path.join(bundleDir, 'baseServerManager.mjs');
await bundleTs({
    entryPoints: [path.join(root, 'Calcpad.Web/frontend/vscode-calcpad/src/baseServerManager.ts')],
    alias: { 'calcpad-frontend': path.join(root, 'Calcpad.Web/frontend/calcpad-frontend/src/index.ts') },
    bundle: true, platform: 'node', format: 'esm', outfile: bundle, logLevel: 'error',
});

// Longer than the server's grace period and poll together
const PAST_GRACE = 14_000;

async function fakeS3() {
    const body = Buffer.from('a = 42\n');
    const sha256 = createHash('sha256').update(body).digest('hex');
    const server = http.createServer((req, res) => {
        if (req.url === '/api/auth/login') return res.end(JSON.stringify({ token: 't', user: {}, serverId: randomUUID() }));
        if (req.url.endsWith('/changes')) {
            const entry = { key: 'a.cpd', sha256, id: null, baseId: null, version: 0, latest: true };
            return res.end(JSON.stringify({ revision: '1', objects: [entry] }));
        }
        res.writeHead(200, { 'X-Calcpad-Key': 'a.cpd', 'X-Calcpad-Sha256': sha256 });
        res.end(body);
    });
    await new Promise(r => server.listen(0, '127.0.0.1', r));
    cleanups.push(() => server.close());
    return `http://127.0.0.1:${server.address().port}`;
}

/** An extension folder with its own copy of the server. */
function install() {
    const base = fs.mkdtempSync(path.join(os.tmpdir(), 'calcpad-lifetime-'));
    fs.cpSync(build, path.join(base, 'bin'), {
        recursive: true,
        filter: source => !['logs', 's3cache'].includes(path.basename(source)),
    });
    const bin = path.join(base, 'bin');
    const lock = path.join(bin, '.calcpad-server.lock');
    cleanups.push(() => {
        // Only a server this test started can be in its lock
        try { process.kill(JSON.parse(fs.readFileSync(lock, 'utf8')).pid, 'SIGKILL'); } catch { /* gone */ }
        fs.rmSync(base, { recursive: true, force: true });
    });
    return {
        base,
        lock,
        clients: path.join(bin, '.calcpad-server.clients'),
        serverPid: () => JSON.parse(fs.readFileSync(lock, 'utf8')).pid,
        downloads: () => fs.existsSync(path.join(bin, 's3cache'))
            ? fs.readdirSync(path.join(bin, 's3cache'), { recursive: true }).filter(f => f.endsWith('.cpd'))
            : [],
    };
}

function openWindow({ base }) {
    const child = spawn(process.execPath, [windowScript, bundle, base], { stdio: ['pipe', 'pipe', 'pipe'] });
    cleanups.push(() => child.kill('SIGKILL'));
    let log = '';
    child.stderr.on('data', data => { log += data; });
    const replies = createInterface({ input: child.stdout })[Symbol.asyncIterator]();
    const exited = new Promise(r => child.once('exit', r));
    const send = async command => {
        child.stdin.write(`${command}\n`);
        const { value, done } = await replies.next();
        assert.ok(!done, log);
        return JSON.parse(value);
    };
    return {
        send,
        start: () => send('start'),
        close: () => { child.stdin.write('close\n'); return exited; },
        kill: () => { child.kill('SIGKILL'); return exited; },
    };
}

const alive = pid => { try { process.kill(pid, 0); return true; } catch { return false; } };
const healthy = async ({ url, token }) =>
    (await fetch(`${url}/api/calcpad/health`, { headers: headers(token) })).ok;

async function until(condition, what, timeoutMs = 20_000) {
    for (const end = Date.now() + timeoutMs; !condition(); await sleep(20)) {
        assert.ok(Date.now() < end, what);
    }
}

async function download({ url, token }, s3) {
    const post = (route, body) =>
        fetch(`${url}/api/${route}`, { method: 'POST', headers: headers(token), body: JSON.stringify(body) });
    assert.ok((await post('s3/session', { url: s3, username: 'u', password: 'p' })).ok);
    assert.ok((await post('calcpad/convert', { content: '#include {s3:test}/a.cpd\na' })).ok);
}

describe('VS Code server lifetime', { concurrency: true }, () => {
    after(() => cleanups.reverse().forEach(cleanup => cleanup()));

    test('stops and deletes its downloads only after the last window goes', async () => {
        const app = install();
        const [a, b] = [openWindow(app), openWindow(app)];
        const [first, second] = [await a.start(), await b.start()];
        assert.equal(second.url, first.url);
        const pid = app.serverPid();
        await download(first, await fakeS3());
        assert.equal(app.downloads().length, 1);

        await a.close();
        await sleep(PAST_GRACE);
        assert.ok(await healthy(second), 'one window left');

        // Reload of the only window
        await b.close();
        const c = openWindow(app);
        assert.equal((await c.start()).url, first.url);

        // A crash: the second window stays, the first leaves a dead marker
        const d = openWindow(app);
        await d.start();
        await c.kill();
        await sleep(PAST_GRACE);
        assert.ok(alive(pid), 'one window left after a crash');
        assert.equal(app.downloads().length, 1);

        await d.kill();
        await until(() => !alive(pid), 'server still running');
        assert.deepEqual(app.downloads(), []);
        assert.ok(!fs.existsSync(app.lock), 'lock left behind');
    });

    test('a window opening during the shutdown gets a new server', async () => {
        const app = install();
        const a = openWindow(app);
        await a.start();
        const pid = app.serverPid();
        await a.close();
        await until(() => fs.existsSync(path.join(app.clients, `stopping-${pid}`)), 'never flagged');
        const b = openWindow(app);
        const server = await b.start();
        assert.notEqual(app.serverPid(), pid);
        await until(() => !alive(pid), 'old server still running');
        assert.ok(await healthy(server));
        await b.close();
    });

    test('a flagged server is not reused, even while it still answers', async () => {
        const app = install();
        const a = openWindow(app);
        await a.start();
        const pid = app.serverPid();
        cleanups.push(() => { if (alive(pid)) process.kill(pid, 'SIGKILL'); });
        fs.writeFileSync(path.join(app.clients, `stopping-${pid}`), '');
        const b = openWindow(app);
        assert.ok(await healthy(await b.start()));
        assert.notEqual(app.serverPid(), pid);
    });

    test('Restart and Stop still work', async () => {
        const app = install();
        const a = openWindow(app);
        await a.start();
        const first = app.serverPid();
        assert.ok(await healthy(await a.send('restart')));
        const second = app.serverPid();
        assert.notEqual(second, first);
        assert.ok(!alive(first));
        await a.send('stop');
        await until(() => !alive(second), 'not stopped');
        assert.ok(!fs.existsSync(app.lock));
        await a.close();
    });
});
