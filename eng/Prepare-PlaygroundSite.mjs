import { access, readFile, readdir } from 'node:fs/promises';
import { join } from 'node:path';

const [directory] = process.argv.slice(2);
if (!directory) {
    throw new Error('Usage: node eng/Prepare-PlaygroundSite.mjs <published-wwwroot>');
}

const framework = join(directory, '_framework');
const assets = await readdir(framework);
if (!assets.includes('dotnet.js') ||
    !assets.some(name => /^dotnet\.native(?:\.[^.]+)?\.wasm$/.test(name))) {
    throw new Error('Playground is missing the .NET WebAssembly runtime.');
}
if (assets.some(name => /^(?:Akbura\.)?AvaloniaEdit(?:\.|-)/.test(name))) {
    throw new Error('The browser Playground must not ship AvaloniaEdit.');
}

// Both the page and the dedicated language worker resolve URLs relative to the
// Playground directory, so the same bundle works at / and /Akbura/Playground/.
await Promise.all([
    'index.html', 'playground.css',
    'editor/app.js', 'editor/app.css',
    'editor/editor.worker.js', 'editor/workspace.worker.js',
].map(path => access(join(directory, path))));

const html = await readFile(join(directory, 'index.html'), 'utf8');
if (!html.includes('./editor/app.js') || !html.includes('./editor/app.css')) {
    throw new Error('Playground index must load the locally bundled Monaco application.');
}
// No isolation service worker or response-header rewriting is necessary:
// the language worker has its own single-threaded .NET runtime and memory.
