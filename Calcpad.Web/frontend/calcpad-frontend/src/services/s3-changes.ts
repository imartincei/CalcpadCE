import type { S3Change, S3Result } from '../types/s3';

export interface S3Refresh {
    reply: S3Result;
    /** False when the request failed or the list is as before. */
    changed: boolean;
    objects: S3Change[];
}

/** Follows one bucket's change list. `get` may go through a relay or straight to the S3 server, and returns null to drop a reply. */
export function createS3ChangeList(get: (ifNoneMatch: string | undefined) => Promise<S3Result | null>) {
    let revision: string | null = null;
    let objects: S3Change[] = [];
    return {
        async refresh(): Promise<S3Refresh | null> {
            const reply = await get(revision === null ? undefined : `"${revision}"`);
            if (!reply) return null;
            const body = reply.data as { revision?: unknown; objects?: unknown } | null;
            let changed = false;
            if (reply.status === 200 && typeof body?.revision === 'string' && Array.isArray(body.objects)) {
                changed = body.revision !== revision;
                revision = body.revision;
                objects = body.objects as S3Change[];
            }
            return { reply, changed, objects };
        },
    };
}
