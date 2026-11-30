import { build } from 'esbuild';
import { mkdir, readFile, writeFile } from 'node:fs/promises';
import { fileURLToPath } from 'node:url';

const projectDirectory = fileURLToPath(new URL('../', import.meta.url));
await mkdir(new URL('../wwwroot/editor/', import.meta.url), { recursive: true });
await build({
    absWorkingDir: projectDirectory,
    entryPoints: {
        app: 'frontend/app.js',
        'workspace.worker': 'frontend/workspace.worker.js',
        'editor.worker': 'node_modules/monaco-editor/esm/vs/editor/editor.worker.js',
    },
    outdir: 'wwwroot/editor',
    bundle: true,
    format: 'esm',
    platform: 'browser',
    target: ['es2022'],
    minify: true,
    legalComments: 'linked',
    loader: { '.ttf': 'file' },
    assetNames: 'assets/[name]-[hash]',
    logLevel: 'info',
});

// Keep the upstream license alongside the locally bundled editor.
const license = await readFile(new URL('../node_modules/monaco-editor/LICENSE', import.meta.url), 'utf8');
await writeFile(new URL('../wwwroot/editor/MONACO-LICENSE.txt', import.meta.url), license);
