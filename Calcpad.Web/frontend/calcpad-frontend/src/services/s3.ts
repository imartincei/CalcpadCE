import type { S3Result, S3UploadReply, S3UploadRequest, S3UploadResponse, S3ObjectInfo } from '../types/s3';
import { fillFileInfo, planFileInfoEdit, readFileInfo, writeFileInfo, type FileInfoStamp } from './file-info';
import type { LineEdit } from './metadata-footer';

/** Mirrors `S3Session.NormalizeBaseUrl`; null when the server would reject the URL. */
export function normalizeS3Url(url: string): string | null {
    try {
        const parsed = new URL(url.trim());
        if (parsed.protocol !== 'http:' && parsed.protocol !== 'https:') return null;
        parsed.search = '';
        parsed.hash = '';
        return parsed.href.replace(/\/+$/, '') + '/';
    } catch {
        return null;
    }
}

/** The footer edits an upload makes; only the identity and last-updated fields replace existing values. */
function planUploadStamp(lines: string[], info: S3ObjectInfo, stamp: FileInfoStamp): LineEdit[] {
    if (!info.baseId || !info.id) return [];
    const current = fillFileInfo(readFileInfo(lines), stamp);
    return planFileInfoEdit(lines, {
        ...current,
        baseId: info.baseId,
        id: info.id,
        version: String(info.version),
        lastUpdatedBy: info.updatedBy || current.lastUpdatedBy,
        lastUpdatedAt: info.updatedAt || current.lastUpdatedAt,
    });
}

/** The document an upload was started from. */
export interface S3UploadTarget {
    /** Its text now, or null when it can no longer be edited. */
    text(): string | null;
    apply(edits: LineEdit[]): boolean | PromiseLike<boolean>;
}

export const CPDZ_KEY_REQUIRED = 'A compiled file must be uploaded with a key ending in .cpdz, so its CalcpadCE file stays hidden.';

const isCompiled = (path: string) => /\.cpdz$/i.test(path);

/** Uploads {@link request}, then stamps the footer of the document as it is by then. */
export async function uploadToS3(
    send: (request: S3UploadRequest) => Promise<S3Result>,
    request: S3UploadRequest,
    stamp: FileInfoStamp,
    target: S3UploadTarget,
): Promise<S3Result> {
    if (isCompiled(request.sourceFilePath ?? '') && !isCompiled(request.key))
        return { status: 400, data: { error: CPDZ_KEY_REQUIRED } };
    const fixed = { ...stamp, now: stamp.now ?? new Date() };
    // Only worksheets carry a footer.
    const worksheet = /\.cpdz?$/i.test(request.key);
    let content = request.content;
    if (worksheet) content = writeFileInfo(content, fillFileInfo(readFileInfo(content.split(/\r?\n/)), fixed));

    const reply = await send({ ...request, content });
    const info = (reply.data as S3UploadResponse | null)?.info;
    if (reply.status !== 200 || !info) return reply;

    let stamped = true;
    if (worksheet) {
        try {
            const text = target.text();
            const edits = text === null ? null : planUploadStamp(text.split(/\r?\n/), info, fixed);
            stamped = edits !== null && (!edits.length || await target.apply(edits));
        } catch {
            stamped = false;
        }
    }
    const data: S3UploadReply = { info, stamped };
    return { status: reply.status, data };
}
