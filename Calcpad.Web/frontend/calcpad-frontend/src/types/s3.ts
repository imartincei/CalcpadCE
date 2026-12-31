export type S3Role = 'Viewer' | 'Contributor' | 'Admin';
export type S3BucketKind = 'Library' | 'Project';

export interface S3User {
    id: string;
    username: string;
    email?: string;
    role: S3Role;
}

export interface S3Session {
    connected: boolean;
    url: string | null;
    user: S3User | null;
}

export interface S3Bucket {
    name: string;
    kind: S3BucketKind;
    createdBy: string;
    createdAt: string;
    access: S3Role;
}

/** One version in a bucket's change list. */
export interface S3Change {
    key: string;
    sha256: string;
    id: string | null;
    baseId: string | null;
    version: number;
    latest: boolean;
    lockedBy?: string | null;
    lockedAt?: string | null;
}

/** An entry of `GET checkouts`: a working copy, or an output not uploaded yet. */
export interface S3Checkout {
    /** Null, like bucket, key, and path, when the record can't be read. */
    kind: 'checkout' | 'output' | null;
    bucket: string | null;
    key: string | null;
    path: string | null;
    baseVersionId: string | null;
    baseVersion: number | null;
    changed: boolean | null;
    missing: boolean | null;
    /** False for outputs; null while the server is unreachable. */
    lockHeld: boolean | null;
    lockedBy: string | null;
    lockedAt: string | null;
    /** An output's worksheet, as "bucket/key" or a path; "" if unsaved. */
    writtenBy: string | null;
    writtenAt: string | null;
    /** Whether an output's key exists on the server; null if unknown. */
    replaces: boolean | null;
    error: string | null;
}

/** The server's version in an `outdated` refusal. */
export interface S3ServerVersion {
    hash: string;
    versionId: string | null;
    version: number;
    updatedBy: string | null;
    updatedAt: string | null;
    text: string | null;
}

export interface S3ObjectInfo {
    key: string;
    storageKey: string;
    latest: boolean;
    baseId: string | null;
    id: string | null;
    version: number;
    size: number;
    sha256: string | null;
    title: string | null;
    author: string | null;
    updatedBy: string | null;
    updatedAt: string | null;
}

/** A relayed local-server response; `data` is the parsed JSON body, or null when it had none. */
export interface S3Result {
    status: number;
    data: unknown;
}

export interface S3UploadRequest {
    bucket: string;
    key: string;
    content: string;
    sourceFilePath?: string;
}

export interface S3UploadResponse {
    info: S3ObjectInfo;
}

/** What the host answers the S3 tab after a successful upload. */
export interface S3UploadReply {
    info: S3ObjectInfo;
    /** False when the new ID and version couldn't be written to the document. */
    stamped: boolean;
}
