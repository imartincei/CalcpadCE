// Stands in for one VS Code window in server-lifetime.test.mjs.
import { createInterface } from 'node:readline';
import { pathToFileURL } from 'node:url';

const [bundle, basePath] = process.argv.slice(2);
const { BaseServerManager } = await import(pathToFileURL(bundle).href);

const logger = { appendLine: line => process.stderr.write(`${line}\n`) };
const manager = new BaseServerManager(basePath, logger);
const reply = value => process.stdout.write(`${JSON.stringify(value)}\n`);

for await (const command of createInterface({ input: process.stdin })) {
    if (command === 'close') break;
    await manager[command]();
    reply({ url: manager.getBaseUrl(), token: manager.getAuthToken() });
}
manager.dispose();
process.exit(0);
