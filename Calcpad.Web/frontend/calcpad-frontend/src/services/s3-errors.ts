/** Messages of the S3 server and the local server's S3 routes, which are sent in English. */
const MESSAGES = [
    // Accounts and buckets
    'Username and password are required',
    'Invalid username or password',
    'Username must be 3-30 characters',
    'Valid email is required',
    'Password must be at least 8 characters',
    'Invalid role',
    'Username or email already exists',
    'User not found',
    'You cannot delete your own account',
    'This is the last active admin',
    'Bucket names are 3-63 lowercase letters, digits, dots or hyphens.',
    'Invalid bucket kind',
    'Bucket already exists',
    'Bucket not found',
    'Bucket \'{bucket}\' not found',
    'Bucket is not empty. Archived versions of overwritten or deleted files still count.',
    // Files
    'Invalid object key \'{key}\'.',
    '\'{name}\' is a reserved file name on Windows.',
    '\'{name}\' is a reserved file name.',
    '\'{key}\' not found',
    '\'{key}\' is empty.',
    '\'{key}\' already exists.',
    '\'{key}\' collides with the existing \'{other}\'.',
    '\'{key}\' is checked out by {user} since {time}.',
    '\'{key}\' is not checked out by you. Check it out before uploading.',
    '\'{key}\' no longer exists on the server.',
    '\'{key}\' is at version {version} (id {id}); upload was based on {expected}.',
    // Modules
    'A personal bucket can\'t have modules. Submit it to a shared bucket.',
    'A note is limited to {count} characters.',
    'Say in the note what has to change.',
    'This version is not waiting for approval.',
    'Only users with QA rights can vet a module.',
    'Someone else has to vet a version you submitted.',
    'Testing has to be approved before the vetting starts.',
    'Testing and vetting both have to be approved first.',
    '\'{key}\' is a vetted module that was changed directly in storage, so it can\'t be used.',
    '\'{key}\' is a module that was removed directly from storage. Restore it, or have an admin delete it.',
    '\'{key}\' is a module, so only an admin can delete it.',
    '\'{key}\' is a module, so it can\'t be changed in place. Submit a new version of it.',
    '\'{key}\' is at version {version}. Copy that version, and make your changes in the copy.',
    '\'{key}\' has another version now, so this one can\'t be approved.',
    '\'{key}\', which the module uses, was changed after the module was submitted. Submit it again.',
    'Line {line}: \'{path}\' is not a file in this bucket.',
    'Line {line}: write \'{path}\' as \'{target}\'. A relative path is looked up beside the worksheet that includes the module.',
    'Line {line}: \'{path}\' was changed directly in storage.',
    'Line {line}: \'{path}\' is not an approved module.',
    // The local server
    'Not signed in to an S3 server.',
    'Files are limited to 100 MB.',
    'Could not reach {url}: {error}',
    '{url} did not answer like a CalcpadCE S3 server.',
    'The S3 server returned no token.',
    'The S3 server returned no server ID. Update the S3 server.',
    'The S3 server returned no version info.',
    'The S3 server URL must be http or https.',
    'Invalid bucket or key.',
    'Invalid path.',
    'The worksheet is not checked out here.',
    'Enter a path in the bucket, ending in .png, .jpg, .jpeg, .gif, .webp, or .svg.',
];

const escaped = (text: string) => text.replace(/[.*+?^${}()|[\]\\]/g, '\\$&');

const PATTERNS = MESSAGES.map(message => ({
    message,
    pattern: new RegExp(`^${message.split(/(\{\w+\})/).map(part =>
        /^\{\w+\}$/.test(part) ? `(?<${part.slice(1, -1)}>.+?)` : escaped(part)).join('')}$`),
}));

/** Translates each line of a server message that is known, and leaves the others as they are. */
export function s3ErrorText(t: (key: string, params: Record<string, unknown>) => string, error: string): string {
    return error.split('\n').map(line => {
        for (const { message, pattern } of PATTERNS) {
            const match = pattern.exec(line);
            if (match) return t(message, { ...match.groups });
        }
        return line;
    }).join('\n');
}
