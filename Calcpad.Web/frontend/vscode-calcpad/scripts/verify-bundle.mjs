// Checks the bundled server and CLI in bin/ against src/downloadedServerDeps.json before packaging:
// the deps.json must be portable, and every runtime asset it lists must either ship in bin/
// or be one the extension downloads on first start, to the path the host will look in.
import { existsSync, readFileSync } from 'node:fs';
import { basename, join, resolve } from 'node:path';
import { fileURLToPath } from 'node:url';

const extRoot = resolve(fileURLToPath(new URL('../', import.meta.url)));
const bin = resolve(process.argv[2] ?? join(extRoot, 'bin'));
const downloaded = JSON.parse(readFileSync(join(extRoot, 'src', 'downloadedServerDeps.json'), 'utf8'));
const errors = [];

for (const apphost of ['Calcpad.Server', 'Calcpad.Server.exe', 'Cli', 'Cli.exe']) {
    if (existsSync(join(bin, apphost))) {
        errors.push(`${apphost} is in bin/. A portable bundle runs through dotnet, and an apphost only runs on the OS that built it.`);
    }
}
for (const manifest of ['Calcpad.Server.deps.json', 'Cli.deps.json']) verifyManifest(manifest);

function verifyManifest(manifest) {
    const deps = JSON.parse(readFileSync(join(bin, manifest), 'utf8'));
    const target = deps.runtimeTarget.name;
    const libraries = deps.targets[target];

    if (target.includes('/')) {
        errors.push(`${manifest}: deps.json targets '${target}'. The bundle must be portable: a RID-specific build cannot find the natives the extension downloads on other platforms.`);
    }
    const downloadedDlls = new Map();
    for (const dep of downloaded.managed) {
        const id = `${dep.nugetPackage}/${dep.version}`;
        if (!libraries[id]?.runtime) {
            errors.push(`${manifest}: ${id} is downloaded by the extension but deps.json has no such runtime library. Update downloadedServerDeps.json.`);
        }
        for (const dll of dep.dlls) downloadedDlls.set(dll, id);
    }

    const expectedNatives = new Map(downloaded.skiaSharp.natives.map(n => [
        `${n.nugetPackage}/${downloaded.skiaSharp.version}`, []]));
    for (const n of downloaded.skiaSharp.natives) {
        expectedNatives.get(`${n.nugetPackage}/${downloaded.skiaSharp.version}`).push(`runtimes/${n.rid}/native/${n.file}`);
    }

    for (const [id, lib] of Object.entries(libraries)) {
        for (const asset of Object.keys(lib.runtime ?? {})) {
            const file = basename(asset);
            const owner = downloadedDlls.get(file);
            if (owner) {
                if (owner !== id) errors.push(`${manifest}: ${file} comes from ${id} in deps.json but is downloaded from ${owner}.`);
                if (existsSync(join(bin, file))) errors.push(`${manifest}: ${file} is in bin/ although the extension downloads it. Was --strip-external-deps passed?`);
            } else if (!existsSync(join(bin, file))) {
                errors.push(`${manifest}: ${file} (${id}) is in deps.json but missing from bin/ and not downloaded by the extension.`);
            }
        }
        for (const asset of Object.keys(lib.native ?? {})) {
            if (!existsSync(join(bin, basename(asset)))) errors.push(`${manifest}: ${basename(asset)} (${id}) is in deps.json but missing from bin/.`);
        }
        for (const [asset, info] of Object.entries(lib.resources ?? {})) {
            const file = join(info.locale, basename(asset));
            if (!existsSync(join(bin, file))) errors.push(`${manifest}: ${file} (${id}) is in deps.json but missing from bin/.`);
        }
        for (const [asset, info] of Object.entries(lib.runtimeTargets ?? {})) {
            if (info.assetType !== 'native') {
                errors.push(`${manifest}: ${asset} (${id}) is a RID-specific ${info.assetType} asset. bin/ ships no runtimes/ folder, so it would be missing.`);
            } else if (!expectedNatives.has(id)) {
                errors.push(`${manifest}: ${asset} (${id}) is a native asset the extension does not download. Add it to downloadedServerDeps.json.`);
            }
        }
    }

    for (const [id, paths] of expectedNatives) {
        if (!libraries[id]) {
            errors.push(`${manifest}: ${id} is downloaded by the extension but is not in deps.json. Check skiaSharp.version in downloadedServerDeps.json.`);
            continue;
        }
        const listed = Object.keys(libraries[id].runtimeTargets ?? {});
        if (listed.length === 0) {
            errors.push(`${manifest}: deps.json lists no runtimes/ natives for ${id}, so the one the extension downloads would never load.`);
            continue;
        }
        for (const path of paths) {
            if (!listed.includes(path)) {
                errors.push(`${manifest}: The extension downloads ${path}, but deps.json for ${id} lists: ${listed.join(', ')}.`);
            }
        }
    }
}

if (errors.length > 0) {
    console.error(`[verify-bundle] ${bin} failed ${errors.length} check(s):`);
    for (const error of errors) console.error(`  - ${error}`);
    process.exit(1);
}
console.log(`[verify-bundle] OK: ${bin} is portable and every runtime asset ships or is downloaded.`);
