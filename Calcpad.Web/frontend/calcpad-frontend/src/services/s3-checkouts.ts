import zh from '../i18n/messages/zh';
import type { S3Checkout, S3Result, S3ServerVersion } from '../types/s3';
import { isCompiledPath } from './cpdz';
import { adoptFileInfo } from './file-info';
import { s3ErrorText } from './s3-errors';

/** An open working copy, as its editor holds it. */
export interface S3EditorDoc {
    /** Its text now, or null once closed. */
    text(): string | null;
    unsaved(): boolean | Promise<boolean>;
    /** Has entered values or forms that a save would not include. */
    blocked(): boolean;
    /** The editor's normal save. False if it failed, was cancelled, or met a newer file on disk. */
    save(): Promise<boolean>;
    /** Closes without a save prompt, unless the text is no longer `expected`. */
    close(expected: string): Promise<boolean>;
    /** Replaces the editor's text with the file on disk; false, changing nothing, if it is no longer `expected`. */
    reload(expected: string): Promise<boolean>;
    /** Puts text in the editor, unsaved, over a file this feature wrote; by default, what it holds. */
    keep(merge?: (text: string, disk: string) => string): Promise<void>;
    /** The file was replaced under unsaved text, so the next save must not overwrite it silently. */
    diverged(): void;
}

export interface S3Conflict {
    bucket: string;
    key: string;
    path: string;
    message: string;
    /** Both null when the versions can't be compared. */
    mine: string | null;
    theirs: string | null;
}

export type S3ResolveChoice = 'mine' | 'theirs' | 'both';

export interface S3CheckoutHost {
    send(method: string, path: string, body?: unknown): Promise<S3Result>;
    find(path: string): S3EditorDoc | null | Promise<S3EditorDoc | null>;
    open(path: string): Promise<void>;
    /** Runs `task`, which rewrites `path`, without it being reported as changed by another program. */
    whileFrozen<T>(path: string, task: () => Promise<T>): Promise<T>;
    /** A modal question; null when dismissed. */
    confirm(title: string, message: string, choices: { id: string; label: string }[]): Promise<string | null>;
    pickKeepAs(suggestedName: string, extension: string): Promise<string | null>;
    /** The text of a working copy that isn't open. */
    read(path: string): Promise<string | null>;
    conflict(conflict: S3Conflict): Promise<S3ResolveChoice | null>;
    alert(message: string): void;
    /** What the app's other windows hold of a file; they share the text of one that is open here too. */
    elsewhere?(path: string): Promise<{ unsaved: boolean; blocked: boolean }>;
    /** Closes the file in the other windows, except where it holds text other than `expected`; false if one kept it. */
    closeElsewhere?(path: string, expected: string | null): Promise<boolean>;
}

export interface S3Target {
    bucket: string;
    key: string;
    /** The local file, for one that is checked out or pending on this computer. */
    path?: string;
}

export interface S3Action extends S3Target {
    action: 'checkout' | 'open' | 'sync' | 'checkin' | 'cancel' | 'release'
        | 'upload' | 'uploadAll' | 'discardOutput' | 'copy';
    /** The version `copy` saves; absent for the latest. */
    versionId?: string;
    /** The outputs `uploadAll` sends. */
    outputs?: S3Target[];
    /** Who `release` takes the lock from; absent for the user's own. */
    lockedBy?: string;
    locale?: string;
}

/** `uploadAll` is split into one action per output. */
type SingleAction = S3Action & { action: Exclude<S3Action['action'], 'uploadAll'> };

export interface S3ActionResult {
    status: number;
    data: { message?: string; error?: boolean };
}

type Translate = (key: string, params?: Record<string, unknown>) => string;

export function s3Translator(locale: string | undefined): Translate {
    return (key, params = {}) => (locale?.startsWith('zh') ? zh[key] ?? key : key)
        .replace(/\{(\w+)\}/g, (all, name) => name in params ? String(params[name]) : all);
}

export const s3Time = (iso: string | null | undefined) => iso ? new Date(iso).toLocaleString() : '';

export const s3KeyPath = (key: string) => key.split('/').map(encodeURIComponent).join('/');

interface Reply {
    status: number;
    data: any;
}

class SessionExpired extends Error {}

const busy = new Set<string>();

/** Runs one S3 tab action. `onWaiting` tells when a prompt starts and stops leaving the file free for others. */
export async function runS3Action(
    host: S3CheckoutHost, action: S3Action, onWaiting?: (waiting: boolean) => void,
): Promise<S3ActionResult> {
    try {
        return action.action === 'uploadAll'
            ? await uploadAll(host, action) : await runOne(host, action as SingleAction, false, onWaiting);
    } catch (error) {
        if (error instanceof SessionExpired) return { status: 401, data: {} };
        return result(error instanceof Error ? error.message : String(error), true);
    }
}

async function uploadAll(host: S3CheckoutHost, action: S3Action): Promise<S3ActionResult> {
    const lines: string[] = [];
    let failed = false;
    for (const output of action.outputs ?? []) {
        let reply: S3ActionResult;
        try {
            reply = await runOne(host, { ...output, action: 'upload', locale: action.locale }, true);
        } catch (error) {
            if (error instanceof SessionExpired) throw error;
            reply = result(error instanceof Error ? error.message : String(error), true);
        }
        failed ||= !!reply.data.error;
        if (reply.data.message) lines.push(`${output.bucket}/${output.key}: ${reply.data.message}`);
    }
    return result(lines.join('\n'), failed);
}

/** A `batch` upload reports a conflict instead of asking about it. */
async function runOne(
    host: S3CheckoutHost, action: SingleAction, batch: boolean, onWaiting?: (waiting: boolean) => void,
): Promise<S3ActionResult> {
    const t = s3Translator(action.locale);
    const id = `${action.bucket}/${action.key}`;
    if (busy.has(id)) return result(t('Another action on {key} is still running.', { key: action.key }), true);
    busy.add(id);
    let held = true;
    /** Prompts that may stay open don't block further actions. */
    const unguarded = async <T>(prompt: () => Promise<T>): Promise<T | null> => {
        busy.delete(id);
        held = false;
        onWaiting?.(true);
        const answer = await prompt();
        if (busy.has(id)) return null;
        busy.add(id);
        held = true;
        onWaiting?.(false);
        return answer;
    };
    try {
        return await new Actions(host, action, t, unguarded, batch).run();
    } finally {
        if (held) busy.delete(id);
    }
}

function result(message?: string, error = false): S3ActionResult {
    return { status: 200, data: { message, error } };
}

class Actions {
    private readonly target: { bucket: string; key: string };
    private readonly key: string;

    constructor(
        private readonly host: S3CheckoutHost,
        private readonly action: SingleAction,
        private readonly t: Translate,
        private readonly unguarded: <T>(prompt: () => Promise<T>) => Promise<T | null>,
        private readonly batch: boolean,
    ) {
        this.key = action.key;
        this.target = { bucket: action.bucket, key: action.key };
    }

    run(): Promise<S3ActionResult> {
        switch (this.action.action) {
            case 'checkout': return this.checkout();
            case 'open': return this.host.open(this.action.path!).then(() => result());
            case 'sync': return this.checkin('sync');
            case 'checkin': return this.checkin('checkin');
            case 'upload': return this.checkin('upload');
            case 'cancel': return this.cancel();
            case 'discardOutput': return this.discardOutput();
            case 'release': return this.release();
            case 'copy': return this.copy();
        }
    }

    private async send(method: string, path: string, body?: unknown): Promise<Reply> {
        const reply = await this.host.send(method, path, body);
        if (reply.status === 401) throw new SessionExpired();
        return reply;
    }

    private post(route: 'checkout' | 'checkin' | 'resolve' | 'discard' | 'copy', extra?: Record<string, unknown>) {
        return this.send('POST', route, { ...this.target, ...extra });
    }

    private text(message: string, params?: Record<string, unknown>): string {
        return this.t(message, { key: this.key, ...params });
    }

    private say(message: string, params?: Record<string, unknown>): S3ActionResult {
        return result(this.text(message, params));
    }

    private fail(message: string, params?: Record<string, unknown>): S3ActionResult {
        return result(this.text(message, params), true);
    }

    /** A message the user must not miss. */
    private warn(message: string, params?: Record<string, unknown>): S3ActionResult {
        const reply = this.fail(message, params);
        this.host.alert(reply.data.message!);
        return reply;
    }

    private refusal(reply: Reply): S3ActionResult {
        const data = reply.data ?? {};
        const params = { user: data.lockedBy, time: s3Time(data.lockedAt), error: data.error, ext: this.extension() };
        switch (data.code) {
            case 'locked': return this.fail('{key} is checked out by {user} since {time}.', params);
            case 'outdated': return this.fail('The server has a newer version. Upload this file on its own to choose which to keep.');
            case 'deleted': return this.deleted();
            case 'missing': return this.fail('The local file of {key} is missing. Cancel or discard it, then try again.');
            case 'no_copy': return this.fail('{key} is not checked out or pending on this computer.');
            case 'name_clash': return this.fail('A file whose name differs from {key} only in upper and lower case is already on this computer.');
            case 'forbidden': return this.fail('You don\'t have write access to this bucket.');
            case 'unreachable': return this.fail('The S3 server can\'t be reached. Nothing was changed, and your local file is kept.');
            case 'io': return this.fail('A local file could not be read or written: {error}', params);
            case 'changed': return this.fail('The local file of {key} changed meanwhile. Try again.');
            case 'exists': return this.fail('A file with that name already exists. Choose another name.');
            case 'busy': return this.fail('Another window or app is working on {key}. Try again.');
            case 'pending_output': return this.fail('{key} has a pending output. Upload or discard it first.');
            case 'bad_path': return this.fail('Choose a folder outside the S3 folders, and a file name ending in {ext}.', params);
            default: return data.error
                ? result(s3ErrorText(this.t, String(data.error)), true)
                : this.fail('Request failed ({status})', { status: reply.status });
        }
    }

    private deleted(): S3ActionResult {
        if (this.action.action === 'checkout') return this.fail('{key} no longer exists on the server.');
        return this.fail(this.action.action === 'upload'
            ? '{key} no longer exists on the server. The output is still pending. Open it to save a copy elsewhere, then discard it.'
            : '{key} no longer exists on the server. Your copy is kept. Upload it as a new file under another name, or cancel the check-out and keep your changes.');
    }

    private extension(): string {
        return /\.[^./]+$/.exec(this.key)?.[0] ?? '';
    }

    private keepAs(suffix = ` (${this.t('mine')})`): Promise<string | null> {
        const name = this.key.split('/').pop()!;
        const extension = this.extension();
        const stem = name.slice(0, name.length - extension.length);
        return this.host.pickKeepAs(`${stem}${suffix}${extension}`, extension.slice(1));
    }

    /** Saves a version as a local file that keeps its ids, and opens it if it is text. */
    private async copy(): Promise<S3ActionResult> {
        const path = await this.unguarded(() => this.keepAs(''));
        if (!path) return result();
        const reply = await this.post('copy', { id: this.action.versionId, path });
        if (reply.status !== 200) return this.refusal(reply);
        if (/\.(cpdz?|csv|txt)$/i.test(this.key)) await this.host.open(reply.data.path);
        return this.say('Saved a copy of {key} to {path}.', { path: reply.data.path });
    }

    private find() {
        return Promise.resolve(this.host.find(this.action.path!));
    }

    private blocked(): S3ActionResult {
        return this.fail('Apply or discard the unsaved properties and input form values of {key} first.');
    }

    /** Saves unsaved text through the editor; false when the action has to stop. */
    private async saveOpen(): Promise<boolean> {
        const doc = await this.find();
        if (!doc || !await doc.unsaved()) return true;
        return await doc.save() && !await doc.unsaved();
    }

    /** Why another window's work on the file stops the action, or null. */
    private async heldElsewhere(): Promise<S3ActionResult | null> {
        const other = await this.host.elsewhere?.(this.action.path!);
        if (other?.blocked) return this.blocked();
        return other?.unsaved && !await this.find()
            ? this.fail('{key} has unsaved changes in another window. Save or discard them there first.') : null;
    }

    /** After the file is gone; adds a warning if another window still holds text of it. */
    private async closeOthers(done: S3ActionResult, expected: string | null): Promise<S3ActionResult> {
        if (await this.host.closeElsewhere?.(this.action.path!, expected) !== false) return done;
        return this.warn('{done} Another window still holds unsaved text of {key}, so use Save As there to keep it.',
            { done: done.data.message });
    }

    private notSaved(): S3ActionResult {
        return this.fail('Nothing was done, because {key} was not saved.');
    }

    private async checkout(): Promise<S3ActionResult> {
        const reply = await this.post('checkout');
        if (reply.status !== 200) return this.refusal(reply);
        let unsaved = false;
        if (!reply.data.existing) {
            // A tab left over from before, so its file was just downloaded again
            const doc = await this.host.find(reply.data.path);
            const text = doc?.text() ?? null;
            if (doc && text !== null) {
                unsaved = await doc.unsaved() || !await doc.reload(text);
                if (unsaved) doc.diverged();
            }
        }
        await this.host.open(reply.data.path);
        if (unsaved)
            return this.warn('Checked out {key}. The editor still holds unsaved text from before, so saving it will ask which version to keep.');
        if (reply.data.existing && reply.data.outdated)
            return this.say('Opened your working copy of {key}. The server has a newer version, so checking in will ask which to keep.');
        return this.say(reply.data.existing ? 'Opened your working copy of {key}.' : 'Checked out {key}.');
    }

    /** Sync, check in and close, or upload a pending output; all are `checkin`. */
    private async checkin(mode: 'sync' | 'checkin' | 'upload'): Promise<S3ActionResult> {
        let retaken = false;
        for (;;) {
            let doc = await this.find();
            if (doc?.blocked()) return this.blocked();
            const other = await this.heldElsewhere();
            if (other) return other;
            if (!await this.saveOpen()) return this.notSaved();
            doc = await this.find();
            const sent = doc?.text() ?? null;

            // A sync rewrites the file, so the editor follows before anything else looks.
            const reply = mode === 'sync'
                ? await this.host.whileFrozen(this.action.path!, async () => {
                    const reply = await this.post('checkin', { keep: true });
                    if (reply.status === 200 && reply.data.replaced) await this.refresh(sent);
                    return reply;
                })
                : await this.post('checkin');

            if (reply.status === 200) {
                const done = mode === 'sync' ? await this.synced(reply.data)
                    : mode === 'upload' ? await this.uploaded(reply.data, sent)
                        : await this.checkedIn(reply.data, sent);
                return mode === 'upload' ? done : this.mentionOutputs(done);
            }
            const code = reply.data?.code;
            if (code === 'not_checked_out' && mode !== 'upload' && !retaken) {
                retaken = true;
                const again = await this.post('checkout');
                if (again.status !== 200) return this.refusal(again);
            } else if (code === 'outdated' && !this.batch) {
                const resolved = await this.resolve(reply.data, mode === 'upload');
                if (resolved) return resolved;
            } else
                return this.refusal(reply);
        }
    }

    /** Shows the synced file's footer, keeping anything typed since it was sent. */
    private async refresh(sent: string | null): Promise<void> {
        const doc = await this.find();
        const current = doc?.text() ?? null;
        if (!doc || current === null) return;
        if (current === sent && await doc.reload(current)) return;
        await doc.keep(isCompiledPath(this.key) ? undefined : adoptFileInfo);
    }

    private async synced(data: any): Promise<S3ActionResult> {
        const version = data.info?.version;
        if (!data.info) return this.fail('{key} no longer exists on the server.');
        if (data.lockHeld === false)
            return this.warn('Synced {key} as version {version}, but the lock could not be kept. Check the file out again to go on.', { version });
        const done = data.uploaded
            ? this.text('Synced {key} as version {version}. It is still checked out.', { version })
            : this.text('Nothing new to sync for {key}. It is still checked out.');
        const doc = await this.find();
        return data.changed || doc && await doc.unsaved()
            ? this.say('{done} Changes made meanwhile are not synced yet.', { done })
            : result(done);
    }

    private async checkedIn(data: any, sent: string | null): Promise<S3ActionResult> {
        const version = data.info?.version;
        if (data.kept) {
            return data.lockHeld
                ? this.warn('Checked in version {version} of {key}. Newer changes were saved meanwhile, and are still checked out.', { version })
                : this.warn('Checked in version {version} of {key}. Newer changes were saved meanwhile, but the lock could not be taken again. Check the file out to send them.', { version });
        }

        const done = !data.info ? this.text('{key} no longer exists on the server, so the check-out was ended.')
            : data.uploaded ? this.text('Checked in {key} as version {version}.', { version })
                : this.text('Nothing new to check in for {key}. The server has version {version}.', { version });
        const { doc, typed } = await this.closeSent(sent);
        if (!typed) return this.closeOthers(result(done), sent);

        const text = doc!.text()!;
        const retaken = await this.host.whileFrozen(this.action.path!, async () => {
            const again = await this.post('checkout');
            // An editor that already followed the new file gets the typed text back
            if (again.status === 200)
                await doc!.keep(isCompiledPath(this.key) ? undefined
                    : (current, disk) => adoptFileInfo(current === disk ? text : current, disk));
            return again.status === 200;
        });
        return this.warn(retaken
            ? '{done} What you typed meanwhile is not checked in. It is still in the editor, and the file is checked out again, so save and check it in.'
            : '{done} What you typed meanwhile is not checked in. It is only in the editor, so use Save As to keep it.', { done });
    }

    private async uploaded(data: any, sent: string | null): Promise<S3ActionResult> {
        const version = data.info?.version;
        if (data.kept)
            return this.fail('Uploaded version {version} of {key}. It was written again meanwhile, so the newer content is still pending.', { version });
        const done = data.uploaded === false
            ? this.text('{key} is already on the server, so it is no longer pending.')
            : this.text('Uploaded {key} as version {version}.', { version });
        const { typed } = await this.closeSent(sent);
        return typed
            ? this.warn('{done} What you typed meanwhile was not uploaded. It is only in the editor, so use Save As to keep it.', { done })
            : this.closeOthers(result(done), sent);
    }

    /** Closes the tab of a file that was sent, unless it holds text typed since. */
    private async closeSent(sent: string | null) {
        const doc = await this.find();
        const current = doc?.text() ?? null;
        if (!doc || current === null) return { doc, typed: false };
        const typed = sent === null ? await doc.unsaved() : current !== sent;
        return { doc, typed: typed || !await doc.close(current) };
    }

    private async mentionOutputs(done: S3ActionResult): Promise<S3ActionResult> {
        const reply = await this.send('GET', 'checkouts');
        const own = [this.action.path, `${this.action.bucket}/${this.key}`];
        const count = ((reply.data?.checkouts ?? []) as S3Checkout[])
            .filter(c => c.kind === 'output' && own.includes(c.writtenBy ?? '')).length;
        if (!count) return done;
        const note = this.text('Outputs of this worksheet still to be uploaded: {count}. See Pending outputs.', { count });
        return result(`${done.data.message} ${note}`, done.data.error);
    }

    /** Null to send again. */
    private async resolve(refused: any, output: boolean): Promise<S3ActionResult | null> {
        let server: S3ServerVersion = refused.server;
        let lockedBy: string | undefined = refused.lockedBy ?? undefined;
        for (;;) {
            const comparable = server.text !== null && !isCompiledPath(this.key);
            const mine = comparable ? (await this.find())?.text() ?? await this.host.read(this.action.path!) : null;
            const choice = await this.unguarded(() => this.host.conflict({
                ...this.target,
                path: this.action.path!,
                message: this.conflictMessage(server, lockedBy, mine !== null, output),
                mine,
                theirs: mine === null ? null : server.text,
            }));
            if (!choice) return this.say('{key} was not sent. Nothing was changed.');

            let keepAs: string | undefined;
            if (choice === 'both') {
                const picked = await this.keepAs();
                if (!picked) continue;
                keepAs = picked;
                if (!await this.saveOpen()) return this.notSaved();
            }

            const before = (await this.find())?.text() ?? null;
            const send = () => this.post('resolve', { choice, serverHash: server.hash, keepAs });
            let typed = false;
            const reply = choice === 'mine' ? await send() : await this.host.whileFrozen(this.action.path!, async () => {
                const reply = await send();
                if (reply.status === 200 && (output || reply.data.replaced)) {
                    const doc = await this.host.find(this.action.path!);
                    if (doc && before !== null) {
                        typed = doc.text() !== before;
                        // An output taken from the server may no longer have a local file
                        if (!typed && output) await doc.close(before);
                        else if (!typed) typed = !await doc.reload(before);
                        if (typed) doc.diverged();
                    }
                }
                return reply;
            });

            if (reply.status === 200) {
                if (choice === 'mine') return null;
                const { replaced, savedAs, lockedBy: holder, lockedAt } = reply.data;
                if (typed)
                    return this.warn(output
                        ? 'The server\'s version of {key} was kept, but what you typed meanwhile is only in the editor, so use Save As to keep it.'
                        : 'The server\'s version of {key} was taken, but what you typed meanwhile is still in the editor.');
                if (replaced === false && holder)
                    return this.warn('Your version was saved to {path}. {user} has had {key} checked out since {time}, so your local file was not replaced.',
                        { path: savedAs, user: holder, time: s3Time(lockedAt) });
                if (output)
                    return this.closeOthers(savedAs
                        ? this.say('Your version was saved to {path}. The server\'s version of {key} was kept.', { path: savedAs })
                        : this.say('The server\'s version of {key} was kept.'), before);
                return savedAs
                    ? this.say('Your version was saved to {path}. {key} now holds the server\'s version.', { path: savedAs })
                    : this.say('{key} now holds the server\'s version, and is still checked out.');
            }

            const code = reply.data?.code;
            if (code === 'outdated') {
                server = reply.data.server;
                lockedBy = reply.data.lockedBy ?? undefined;
            } else if (code === 'exists' || code === 'bad_path') {
                this.host.alert(this.refusal(reply).data.message!);
            } else
                return this.refusal(reply);
        }
    }

    private conflictMessage(server: S3ServerVersion, lockedBy: string | undefined, comparable: boolean, output: boolean): string {
        const params = { user: server.updatedBy || this.t('Someone'), version: server.version };
        const parts = [output
            ? this.text('The server has version {version} of {key}, saved by {user}, which this output was not based on.', params)
            : this.text('{user} saved version {version} of {key} on the server after you checked it out.', params)];
        if (lockedBy) parts.push(this.t('{user} has it checked out now.', { user: lockedBy }));
        if (!comparable) parts.push(this.t('The two versions can\'t be compared here.'));
        parts.push(this.t('Choose which version to keep.'));
        return parts.join(' ');
    }

    private async cancel(): Promise<S3ActionResult> {
        let doc = await this.find();
        if (doc?.blocked()) return this.blocked();
        const other = await this.heldElsewhere();
        if (other) return other;
        const unsaved = !!doc && await doc.unsaved();
        let expected = doc?.text() ?? null;

        let reply = unsaved ? null : await this.post('discard');
        if (!reply || reply.data?.code === 'changed') {
            for (;;) {
                const choice = await this.host.confirm(this.t('Cancel check-out'),
                    this.text('{key} has changes that were not checked in.'),
                    [
                        { id: 'keep', label: this.t('Keep as local file') },
                        { id: 'discard', label: this.t('Throw away') },
                    ]);
                if (!choice) return this.say('{key} is still checked out.');
                let keepAs: string | undefined;
                if (choice === 'keep') {
                    const picked = await this.keepAs();
                    if (!picked) continue;
                    keepAs = picked;
                    if (!await this.saveOpen()) return this.notSaved();
                }
                doc = await this.find();
                expected = doc?.text() ?? null;
                reply = await this.post('discard', keepAs ? { keepAs } : { force: true });
                const code = reply.data?.code;
                if (code !== 'exists' && code !== 'bad_path') break;
                this.host.alert(this.refusal(reply).data.message!);
            }
        }

        if (reply!.status !== 200) return this.refusal(reply!);
        const { discarded, savedAs } = reply!.data;
        if (!discarded)
            return this.warn('Newer changes to {key} were saved meanwhile, so your copy was kept. The lock was released.');
        const done = savedAs
            ? this.text('Your changes to {key} were saved to {path}, and the check-out was cancelled.', { path: savedAs })
            : this.text('The check-out of {key} was cancelled.');
        doc = await this.find();
        const current = doc?.text() ?? null;
        if (!doc || current === null || current === expected && await doc.close(current))
            return this.closeOthers(result(done), expected);
        return this.warn('{done} The editor holds text typed meanwhile, so use Save As to keep it.', { done });
    }

    private async discardOutput(): Promise<S3ActionResult> {
        const choice = await this.host.confirm(this.t('Discard output'),
            this.text('Delete the pending output {key}? It has not been uploaded.'),
            [{ id: 'discard', label: this.t('Discard') }]);
        if (!choice) return result();
        const other = await this.heldElsewhere();
        if (other) return other;
        let doc = await this.find();
        const unsaved = !!doc && await doc.unsaved();
        const expected = doc?.text() ?? null;
        const reply = await this.post('discard', { force: true });
        if (reply.status !== 200) return this.refusal(reply);
        if (reply.data.discarded === false)
            return this.fail('{key} was written again meanwhile, so it was kept.');
        const done = this.text('Discarded the pending output {key}.');
        doc = await this.find();
        const current = doc?.text() ?? null;
        if (!doc || current === null || !unsaved && current === expected && await doc.close(current))
            return this.closeOthers(result(done), expected);
        return this.warn('{done} The editor holds unsaved text, so use Save As to keep it.', { done });
    }

    /** Releases a lock that has no working copy here, or that someone else holds. */
    private async release(): Promise<S3ActionResult> {
        const user = this.action.lockedBy;
        const message = user
            ? this.text('Release the lock {user} has on {key}? Their changes are not checked in, and their check-in may then conflict.', { user })
            : this.text('Release your lock on {key}? Its working copy is not on this computer, and checking it in from elsewhere may then conflict.');
        const choice = await this.host.confirm(this.t('Release lock'), message,
            [{ id: 'release', label: this.t('Release lock') }]);
        if (!choice) return result();
        const path = `remote/buckets/${encodeURIComponent(this.action.bucket)}/locks/${s3KeyPath(this.key)}`;
        const reply = await this.send('DELETE', user ? path : `${path}?own=true`);
        return reply.status >= 200 && reply.status < 300
            ? this.say('Released the lock on {key}.')
            : this.refusal(reply);
    }
}
