import assert from 'node:assert/strict';
import { execFile } from 'node:child_process';
import { mkdir, mkdtemp, rm, writeFile } from 'node:fs/promises';
import { tmpdir } from 'node:os';
import { dirname, join } from 'node:path';
import { fileURLToPath } from 'node:url';
import { promisify } from 'node:util';
import test from 'node:test';

const run = promisify(execFile);
const prepare = fileURLToPath(new URL('./Prepare-PlaygroundSite.mjs', import.meta.url));

async function publishedPlayground(t, extraAssets = []) {
    const directory = await mkdtemp(join(tmpdir(), 'akbura-monaco-deployment-'));
    t.after(() => rm(directory, { recursive: true, force: true }));
    // Deliberately omit dotnet.native.worker.mjs and any isolation service worker.
    // This represents the single-threaded runtime used in the page and language worker.
    const assets = [
        '_framework/dotnet.js', '_framework/dotnet.native.123.wasm',
        'playground.css', 'editor/app.js', 'editor/app.css',
        'editor/editor.worker.js', 'editor/workspace.worker.js', ...extraAssets,
    ];
    for (const asset of assets) {
        const path = join(directory, asset);
        await mkdir(dirname(path), { recursive: true });
        await writeFile(path, 'fixture');
    }
    await writeFile(join(directory, 'index.html'),
        '<link rel="stylesheet" href="./editor/app.css"><script type="module" src="./editor/app.js"></script>');
    return directory;
}

test('a complete Monaco bundle deploys without shared-memory WASM or isolation', async t => {
    const directory = await publishedPlayground(t);
    await run(process.execPath, [prepare, directory]);
});

test('deployment rejects a missing language worker', async t => {
    const directory = await publishedPlayground(t);
    await rm(join(directory, 'editor/workspace.worker.js'));
    await assert.rejects(run(process.execPath, [prepare, directory]), /workspace\.worker\.js/);
});

test('deployment rejects a browser dependency on AvaloniaEdit', async t => {
    const directory = await publishedPlayground(t, ['_framework/Akbura.AvaloniaEdit.abc.wasm']);
    await assert.rejects(run(process.execPath, [prepare, directory]), /must not ship AvaloniaEdit/);
});

test('deployment rejects an index that still loads the old Avalonia editor entry point', async t => {
    const directory = await publishedPlayground(t);
    await writeFile(join(directory, 'index.html'), '<div id="out"></div>');
    await assert.rejects(run(process.execPath, [prepare, directory]), /locally bundled Monaco/);
});
