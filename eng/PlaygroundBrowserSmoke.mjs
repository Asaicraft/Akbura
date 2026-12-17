import assert from 'node:assert/strict';
import { createServer } from 'node:http';
import { readFile } from 'node:fs/promises';
import { createRequire } from 'node:module';
import { extname, resolve, sep } from 'node:path';

const require = createRequire(new URL('../src/Playground/Akbura.Playground.Browser/package.json', import.meta.url));
const { chromium } = require('playwright');
const [directory] = process.argv.slice(2);
if (!directory) throw new Error('Usage: node eng/PlaygroundBrowserSmoke.mjs <published-wwwroot>');

const root = resolve(directory);
const types = { '.html': 'text/html', '.js': 'text/javascript', '.mjs': 'text/javascript', '.css': 'text/css',
    '.json': 'application/json', '.wasm': 'application/wasm', '.png': 'image/png', '.ttf': 'font/ttf' };
const server = createServer(async (request, response) => {
    try {
        let path = decodeURIComponent(new URL(request.url, 'http://localhost').pathname);
        if (path.startsWith('/Akbura/Playground/')) path = path.slice('/Akbura/Playground'.length);
        if (path === '/.smoke-host') {
            response.writeHead(200, { 'Content-Type': 'text/html' });
            response.end('<!doctype html><html><body>WASM integration smoke host</body></html>');
            return;
        }
        if (path.endsWith('/')) path += 'index.html';
        const file = resolve(root, '.' + path);
        if (!file.startsWith(root + sep)) throw new Error('Invalid asset path.');
        const contents = await readFile(file);
        response.writeHead(200, { 'Content-Type': types[extname(file)] ?? 'application/octet-stream' });
        response.end(contents);
    } catch {
        response.writeHead(404);
        response.end('Not found');
    }
});
await new Promise(resolve => server.listen(0, '127.0.0.1', resolve));
const origin = `http://127.0.0.1:${server.address().port}`;
let browser;
try {
    browser = await chromium.launch({ headless: true,
        executablePath: process.env.PLAYWRIGHT_CHROMIUM_EXECUTABLE || undefined });
    const page = await browser.newPage({ viewport: { width: 1440, height: 900 } });
    const pageErrors = [];
    page.on('pageerror', error => {
        pageErrors.push(error.message);
        process.stderr.write(`Browser uncaught error: ${error.stack ?? error.message}\n`);
    });
    page.on('console', message => {
        if (message.type() === 'error') process.stderr.write(`Browser console: ${message.text()}\n`);
        else if (message.text().startsWith('[WASM smoke]')) process.stdout.write(`${message.text()}\n`);
    });
    page.on('worker', worker => {
        process.stdout.write(`Worker started: ${worker.url()}\n`);
        worker.on('console', message => {
            const output = message.type() === 'error' ? process.stderr : process.stdout;
            output.write(`Worker console (${worker.url()}): ${message.text()}\n`);
        });
    });

    // Exercise the real exported C# methods in a real module worker, including
    // projected C# services and compilation. These are not mocked responses.
    await page.goto(`${origin}/Akbura/Playground/.smoke-host`);
    const results = await page.evaluate(async base => {
        const worker = new Worker(new URL('editor/workspace.worker.js', base), { type: 'module' });
        const pending = new Map();
        let sequence = 0;
        const rejectRequest = (item, error, stack) => {
            const detail = `WASM worker ${item.stage} (${item.method}, request ${item.id}): ${error}`;
            console.error(`[WASM smoke] FAIL ${detail}${stack ? `\n${stack}` : ''}`);
            item.reject(new Error(`${detail}${stack ? `\n${stack}` : ''}`));
        };
        const fail = (error, stack) => {
            for (const item of pending.values()) {
                clearTimeout(item.timer);
                rejectRequest(item, error, stack);
            }
            pending.clear();
        };
        worker.addEventListener('error', event => fail(
            `${event.message} at ${event.filename}:${event.lineno}:${event.colno}`, event.error?.stack));
        worker.addEventListener('messageerror', () => fail('Could not deserialize the worker response.'));
        worker.addEventListener('message', ({ data }) => {
            if (data.type === 'fatal') { fail(data.error, data.stack); return; }
            const item = pending.get(data.id);
            if (!item) return;
            pending.delete(data.id);
            clearTimeout(item.timer);
            if (data.error || data.cancelled) rejectRequest(item, data.error ?? 'Request was cancelled.', data.stack);
            else {
                console.info(`[WASM smoke] DONE ${item.stage} (${item.method}, request ${item.id}, ${Math.round(performance.now() - item.started)} ms)`);
                item.resolve(data.result);
            }
        });
        const request = (stage, payload) => new Promise((resolve, reject) => {
            const id = ++sequence;
            const item = { id, stage, method: payload.method, resolve, reject, started: performance.now() };
            item.timer = setTimeout(() => {
                pending.delete(id);
                rejectRequest(item, 'Timed out after 180 seconds.');
            }, 180_000);
            pending.set(id, item);
            console.info(`[WASM smoke] START ${stage} (${payload.method}, request ${id})`);
            worker.postMessage({ type: 'request', id, payload });
        });
        try {
            const catalog = await request('initialize catalog', { method: 'initialize' });
            const counter = catalog.examples.find(example => example.id === 'counter');
            const file = counter.files[0];
            const source = 'using Avalonia.Controls;\n\n<But';
            let revision = await request('set native completion source', { method: 'change', uri: file.uri, baseVersion: 1, version: 2, text: source });
            const native = await request('native completion', { method: 'complete', uri: file.uri, version: 2,
                projectVersion: revision.projectVersion, position: source.length, isExplicit: true });

            const csharpSource = 'using System;\nusing Avalonia.Controls;\n\n<Border Width={Math.Ab} />';
            revision = await request('set projected C# source', { method: 'change', uri: file.uri, baseVersion: 2, version: 3, text: csharpSource });
            const projected = await request('projected C# completion', { method: 'complete', uri: file.uri, version: 3,
                projectVersion: revision.projectVersion, position: csharpSource.indexOf('Math.Ab') + 'Math.Ab'.length,
                isExplicit: true });

            const importSource = 'using Avalonia.Controls;\n\nstate ObservableCollec items = default;\n\n<StackPanel/>';
            revision = await request('set projected C# auto-import source', { method: 'change', uri: file.uri,
                baseVersion: 3, version: 4, text: importSource });
            const imports = await request('projected C# auto-import completion', { method: 'complete', uri: file.uri, version: 4,
                projectVersion: revision.projectVersion,
                position: importSource.indexOf('ObservableCollec') + 'ObservableCollec'.length, isExplicit: true });
            const imported = imports.items.find(item => item.label === 'ObservableCollection');
            if (!imported) throw new Error(`Projected C# auto-import did not return ObservableCollection: ${imports.items.map(item => item.label).join(', ')}`);
            const importEdits = [{ ...imported.range, text: imported.insertText }, ...(imported.additionalTextEdits ?? [])];
            let importedSource = importSource;
            for (const edit of importEdits.sort((left, right) => right.start - left.start)) {
                importedSource = importedSource.slice(0, edit.start) + edit.text + importedSource.slice(edit.start + edit.length);
            }

            revision = await request('restore counter source', { method: 'change', uri: file.uri, baseVersion: 4, version: 5, text: file.text });
            const compiled = await request('compile counter', { method: 'compile', exampleId: counter.id, projectVersion: revision.projectVersion });
            const themes = catalog.examples.find(example => example.id === 'control-themes');
            const themeCompilation = await request('compile AKCSS themes', { method: 'compile', exampleId: themes.id, projectVersion: themes.projectVersion });
            const invalid = await request('reject stale diagnostics', { method: 'diagnostics', uri: file.uri, version: 4, projectVersion: revision.projectVersion });
            return {
                examples: catalog.examples.map(example => example.id),
                nativeLabels: native.items.map(item => item.label),
                projectedLabels: projected.items.map(item => item.label),
                importedSource,
                compiled: compiled.success, compilationDiagnostics: compiled.diagnostics,
                themeCompiled: themeCompilation.success, themeDiagnostics: themeCompilation.diagnostics,
                emittedImage: !!compiled.imageBase64, staleRejected: invalid.stale === true,
            };
        } finally {
            worker.terminate();
            fail('Worker probe finished.');
        }
    }, `${origin}/Akbura/Playground/`);
    assert.ok(results.examples.includes('control-themes'));
    assert.ok(results.nativeLabels.includes('Button'), JSON.stringify(results.nativeLabels));
    assert.ok(results.projectedLabels.some(label => label.startsWith('Abs')), JSON.stringify(results.projectedLabels));
    assert.ok(results.importedSource.includes('using System.Collections.ObjectModel;'), results.importedSource);
    assert.ok(results.importedSource.includes('state ObservableCollection items = default;'), results.importedSource);
    assert.equal(results.compiled, true, JSON.stringify(results.compilationDiagnostics));
    assert.equal(results.themeCompiled, true, JSON.stringify(results.themeDiagnostics));
    assert.equal(results.emittedImage, true);
    assert.equal(results.staleRejected, true);
    process.stdout.write('PASS: real WASM worker initialization, native/C# completion, canonical auto-import edits, AKCSS compilation, stale rejection.\n');

    const input = page.getByRole('textbox', { name: 'Akbura source code editor', exact: true });
    const replaceSource = async source => {
        await input.focus();
        await page.keyboard.press('Control+a');
        await page.keyboard.insertText(source);
    };
    const waitForPreview = async (expected = 'Updated') => {
        await page.waitForFunction(() => ['Updated', 'Compile failed', 'Preview failed', 'Preview unavailable', 'Offline']
            .includes(document.querySelector('#preview-status')?.textContent), null, { timeout: 180_000 });
        assert.equal(await page.locator('#preview-status').textContent(), expected,
            await page.locator('#preview-diagnostics').textContent());
    };
    const expectCode = async text => {
        await page.waitForFunction(value => Array.from(document.querySelectorAll('#editor .view-line'))
            .some(line => line.textContent.replaceAll('\u00a0', ' ').includes(value)), text, { timeout: 10_000 });
    };
    const accept = async label => {
        await page.keyboard.press('Control+Space');
        const selected = page.locator('.suggest-widget.visible .monaco-list-row.focused').filter({ hasText: label });
        await selected.waitFor({ timeout: 120_000 });
        await page.keyboard.press('Enter');
    };

    // Exercise Monaco itself, not just a reconstruction of the worker's edits.
    for (const prefix of ['/', '/Akbura/Playground/']) {
        await page.goto(origin + prefix);
        await page.locator('.monaco-editor').waitFor({ timeout: 180_000 });
        await waitForPreview();
        await page.click('#run');
        await waitForPreview();
        await replaceSource('using Avalonia.Controls;\n\n<But');
        await accept('Button');
        await expectCode('<Button');
        await page.keyboard.press('Control+z');
        await expectCode('<But');
        assert.equal(await page.locator('#cursor-position').textContent(), 'Ln 3, Col 5');
        await replaceSource('using Avalonia.Controls;\n\n<TextBlock Text="Monaco live preview" />');
        await waitForPreview();
        await page.selectOption('#example', 'control-themes');
        await waitForPreview();
        const options = await page.locator('#file option').allTextContents();
        assert.ok(options.some(option => option.endsWith('.akcss')), JSON.stringify(options));
        await page.selectOption('#file', { index: 1 });
        await input.focus();
        await page.keyboard.press('Control+Home');
        await page.keyboard.insertText('//🏔');
        await page.selectOption('#file', { index: 0 });
        await page.selectOption('#file', { index: 1 });
        await expectCode('//🏔@using Avalonia;');
        await page.keyboard.press('Control+z');
        await waitForPreview();
        await expectCode('@using Avalonia;');
        assert.equal(await page.locator('#editor .view-line').first().textContent().then(text => text.includes('🏔')), false);
        await page.selectOption('#example', 'counter');
        await waitForPreview();
        await expectCode('Monaco live preview');
        process.stdout.write('PASS: Monaco input, completion acceptance, undo, repeated Run and AKCSS switching at ' + prefix + '\n');
    }

    const tail = ' items = default;';
    await replaceSource('using Avalonia.Controls;\n\nstate ObservableCollec' + tail + '\n\n<StackPanel/>');
    await page.keyboard.press('Control+Home');
    await page.keyboard.press('ArrowDown');
    await page.keyboard.press('ArrowDown');
    await page.keyboard.press('End');
    for (let i = 0; i < tail.length; i++) await page.keyboard.press('ArrowLeft');
    await accept('ObservableCollection');
    await expectCode('using System.Collections.ObjectModel;');
    await expectCode('state ObservableCollection items = default;');
    assert.match(await page.locator('#cursor-position').textContent(), /Col 27$/);
    await page.keyboard.press('Control+z');
    await expectCode('state ObservableCollec items = default;');
    process.stdout.write('PASS: real C# completion import, caret and undo.\n');

    const valid = 'using Avalonia.Controls;\n\n<TextBlock Text="Preview 1" />';
    const capturePreview = async () => {
        // Compare the same region across renders, independent of fonts and diagnostics panel height.
        await page.evaluate(() => new Promise(resolve => requestAnimationFrame(() => requestAnimationFrame(resolve))));
        const { x, y } = await page.locator('#preview').boundingBox();
        return page.screenshot({ clip: { x, y, width: 150, height: 45 } });
    };
    await replaceSource(valid);
    await waitForPreview();
    const rendered = await capturePreview();
    await replaceSource('using Avalonia.Controls;\n\n<TextBlock Text={missingName} />');
    await waitForPreview('Compile failed');
    assert.ok(await page.locator('#preview-diagnostics').isVisible());
    assert.ok(rendered.equals(await capturePreview()), 'A failed compilation replaced the last valid frame.');
    await replaceSource(valid);
    await waitForPreview();
    assert.equal(await page.locator('#preview-diagnostics').isVisible(), false);
    process.stdout.write('PASS: live preview recovers from a compile error.\n');

    const languageWorker = page.workers().find(worker => worker.url().endsWith('/editor/workspace.worker.js'));
    assert.ok(languageWorker);
    await languageWorker.evaluate(() => self.postMessage({ type: 'fatal', error: 'Simulated worker failure' }));
    await page.locator('#restart').waitFor();
    // Replace one digit so a single undo has an unambiguous boundary on native EditContext too.
    await input.focus();
    await page.keyboard.press('Control+End');
    for (let i = 0; i < '" />'.length; i++) await page.keyboard.press('ArrowLeft');
    await page.keyboard.press('Shift+ArrowLeft');
    await page.keyboard.insertText('2');
    await expectCode('Preview 2');
    await page.click('#restart');
    await waitForPreview();
    await expectCode('Preview 2');
    assert.ok(!rendered.equals(await capturePreview()), 'The restarted worker did not render the offline edit.');
    assert.ok(page.workers().some(worker => worker !== languageWorker && worker.url().endsWith('/editor/workspace.worker.js')));
    await input.focus();
    await page.keyboard.press('Control+z');
    await expectCode('Preview 1');
    await waitForPreview();
    assert.ok(rendered.equals(await capturePreview()), 'Undo did not restore the original preview.');
    process.stdout.write('PASS: worker restart retains offline edits and Monaco undo history.\n');
    assert.deepEqual(pageErrors, [], 'The browser raised uncaught errors.');
} finally {
    await browser?.close();
    await new Promise(resolve => server.close(resolve));
}
