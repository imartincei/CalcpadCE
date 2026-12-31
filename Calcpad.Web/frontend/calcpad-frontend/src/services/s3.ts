import type { S3Current, S3Result, S3UploadReply, S3UploadRequest, S3UploadResponse, S3ObjectInfo } from '../types/s3';
import { fillFileInfo, planFileInfoEdit, readFileInfo, stampFileInfo, writeFileInfo, type FileInfoStamp } from './file-info';
import type { LineEdit } from './metadata-footer';
import { bytesToBase64, isImageExtension, type PickedImage } from './image-utils';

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

/** A file in the default working folder for check-outs and pending outputs. */
export const isS3WorkingCopy = (path: string | null | undefined) => /[\\/]s3-checkouts[\\/]/.test(path ?? '');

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
    // A checked-out file stays as it is. Uploaded under another key it is a new file, but a module version keeps its ids
    const copy = isS3WorkingCopy(request.sourceFilePath);
    if (worksheet) {
        const current = readFileInfo(content.split(/\r?\n/));
        content = writeFileInfo(content, copy && !request.module
            ? stampFileInfo(current, { ...fixed, newIdentity: true }) : fillFileInfo(current, fixed));
    }

    const reply = await send({ ...request, content });
    const info = (reply.data as S3UploadResponse | null)?.info;
    if (reply.status !== 200 || !info) return reply;

    let stamped = true;
    if (worksheet && !copy) {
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

/** The bucket path to upload a pasted image to; a folder, or a name without an extension, is completed. */
export function s3ImagePath(input: string, filename: string): string {
    const path = input.trim();
    if (!path || /[\\/]$/.test(path)) return path + filename;
    return isImageExtension(path.split('.').pop() ?? '') ? path : path + filename.slice(filename.lastIndexOf('.'));
}

export interface S3ImageHost {
    send(request: { sourceFilePath: string; path: string; data: string; replace?: string }): Promise<S3Result>;
    /** Asks for a path in the bucket; null when dismissed. */
    askPath(path: string, error?: string): Promise<string | null | undefined>;
    /** Whether to replace an existing image, use another name, or null to stop. */
    askReplace(message: string): Promise<'replace' | 'rename' | null | undefined>;
}

/**
 * Uploads an image beside a checked-out worksheet, asking again while the path is refused.
 * Returns the source that refers to it from there, or null when it was cancelled.
 */
export async function uploadS3Image(
    host: S3ImageHost,
    sourceFilePath: string,
    image: Pick<PickedImage, 'data' | 'filename'>,
    askFirst: boolean,
): Promise<string | null> {
    const data = bytesToBase64(image.data);
    let path = `images/${image.filename}`;
    let ask = askFirst;
    let error: string | undefined;
    for (;;) {
        if (ask) {
            const entered = await host.askPath(path, error);
            if (entered == null) return null;
            path = s3ImagePath(entered, image.filename);
        }
        ask = true;
        let replace: string | undefined;
        for (;;) {
            const { status, data: body } = await host.send({ sourceFilePath, path, data, replace });
            const reply = body as { src?: string; error?: string; code?: string; current?: S3Current | null } | null;
            if (status === 200 && reply?.src) return reply.src;
            error = reply?.error ?? 'The image could not be uploaded.';
            if (reply?.code !== 'exists' || !reply.current) break;
            error = `${path} already exists in the bucket. Enter another name.`;
            const choice = await host.askReplace(`${path} already exists in the bucket. Replace it? The old image is archived.`);
            if (!choice) return null;
            if (choice === 'rename') break;
            replace = reply.current.id;
        }
    }
}
