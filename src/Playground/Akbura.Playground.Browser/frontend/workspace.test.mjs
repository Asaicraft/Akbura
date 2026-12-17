import test from 'node:test';
import assert from 'node:assert/strict';
import { WorkspaceClient } from './worker-client.mjs';
import { RequestQueue } from './request-queue.mjs';
import { ExampleSynchronizer, isCurrentResponse, minimalChange, reconnectExamples } from './document-sync.mjs';
import { completionSnippet, encodeSemanticTokens, rangeFromOffsets, semanticTokenTypes } from './editor-protocol.mjs';
import { CompletionEditGuard } from './completion-edit-guard.mjs';

function deferred() {
    let resolve;
    let reject;
    const promise = new Promise((accept, fail) => { resolve = accept; reject = fail; });
    return { promise, resolve, reject };
}

class FakeWorker extends EventTarget {
    messages = [];
    terminated = false;
    postMessage(message) { this.messages.push(message); }
    respond(message) { this.dispatchEvent(new MessageEvent('message', { data: message })); }
    terminate() { this.terminated = true; }
}

class TextModel {
    constructor(text) { this.text = text; this.version = 1; }
    set(text) { this.text = text; this.version++; }
    getValue() { return this.text; }
    getValueLength() { return this.text.length; }
    getVersionId() { return this.version; }
    isDisposed() { return false; }
    getLineCount() { return this.text.split(/\r?\n/).length; }
    getLineMaxColumn(lineNumber) { return this.text.split(/\r?\n/)[lineNumber - 1].length + 1; }
    getPositionAt(offset) {
        const preceding = this.text.slice(0, offset);
        const lines = preceding.split(/\r?\n/);
        return { lineNumber: lines.length, column: lines.at(-1).length + 1 };
    }
    getOffsetAt({ lineNumber, column }) {
        let offset = 0;
        for (let line = 1; line < lineNumber; line++) offset = this.text.indexOf('\n', offset) + 1;
        return offset + column - 1;
    }
}

function example(text = 'alpha\r\nβ😀') {
    const model = new TextModel(text);
    const file = { uri: 'file:///playground/Test.akbura', text, version: 1, model };
    const result = { id: 'test', epoch: 0, projectVersion: 1, files: [file] };
    file.example = result;
    return result;
}

test('cancelled RPC rejects immediately and discards its late worker response', async () => {
    const worker = new FakeWorker();
    const client = new WorkspaceClient(worker);
    const controller = new AbortController();
    const promise = client.request({ method: 'complete' }, { signal: controller.signal });
    const rejected = assert.rejects(promise, { name: 'AbortError' });
    controller.abort();
    await rejected;
    assert.deepEqual(worker.messages[1], { type: 'cancel', id: 1 });
    worker.respond({ type: 'response', id: 1, result: { items: ['old'] } });
    const next = client.request({ method: 'hover' });
    worker.respond({ type: 'response', id: 2, result: { hover: 'new' } });
    assert.deepEqual(await next, { hover: 'new' });
    client.dispose();
});

test('worker failure rejects every outstanding RPC and future requests', async () => {
    const worker = new FakeWorker();
    const client = new WorkspaceClient(worker);
    const first = assert.rejects(client.request({ method: 'initialize' }), /broken runtime/);
    const second = assert.rejects(client.request({ method: 'complete' }), /broken runtime/);
    worker.respond({ type: 'fatal', error: 'broken runtime' });
    await Promise.all([first, second]);
    await assert.rejects(client.request({ method: 'hover' }), /broken runtime/);
    client.dispose();
    assert.equal(worker.terminated, true);
});

test('idle worker failures request recovery once and normal disposal stays silent', () => {
    const worker = new FakeWorker();
    const errors = [];
    const client = new WorkspaceClient(worker, error => errors.push(error.message));
    worker.respond({ type: 'fatal', error: 'runtime exited' });
    worker.dispatchEvent(new Event('messageerror'));
    assert.equal(worker.terminated, true);
    client.dispose();
    new WorkspaceClient(new FakeWorker(), error => errors.push(error.message)).dispose();
    assert.deepEqual(errors, ['runtime exited']);
});

test('reconnecting replays edits from every model and ignores an old in-flight acknowledgement', async () => {
    const state = example('alpha');
    const file = state.files[0];
    const styles = { uri: 'file:///playground/Styles.akcss', text: 'old', version: 1, model: new TextModel('old'), example: state };
    state.files.push(styles);
    const catalog = [{ id: state.id, projectVersion: 1, files: state.files.map(({ uri, text, version }) => ({ uri, text, version })) }];
    const pending = deferred();
    state.synchronizer = new ExampleSynchronizer(state, () => pending.promise);
    file.model.set('bravo');
    const oldFlush = state.synchronizer.flush();
    file.model.set('beta🏔');
    styles.model.set('new');
    const changes = [];
    reconnectExamples([state], catalog, async payload => {
        changes.push(payload);
        return { version: payload.version, projectVersion: changes.length + 1 };
    });
    await state.synchronizer.flush();
    pending.resolve({ version: 2, projectVersion: 42 });
    await oldFlush;
    assert.deepEqual(changes.map(change => [change.uri, change.baseVersion, change.version]),
        [[file.uri, 1, 3], [styles.uri, 1, 2]]);
    assert.equal(file.remoteText, 'beta🏔');
    assert.equal(styles.remoteText, 'new');
    assert.equal(state.projectVersion, 3);
    assert.equal(isCurrentResponse({ uri: file.uri, version: 3, projectVersion: 3 }, file, 3, 0), false);
});

test('restarting against different server examples cannot overwrite local edits', () => {
    const state = example();
    state.files[0].model.set('unsaved');
    assert.throws(() => reconnectExamples([state], [{ id: state.id, files: [] }], assert.fail), /changed on the server/);
    assert.equal(state.files[0].model.getValue(), 'unsaved');
});

test('RPC timeout sends cancellation and settles instead of leaking a pending promise', async () => {
    const worker = new FakeWorker();
    const client = new WorkspaceClient(worker);
    await assert.rejects(client.request({ method: 'analyze' }, { timeout: 5 }), /analyze request timed out/);
    assert.deepEqual(worker.messages.at(-1), { type: 'cancel', id: 1 });
    client.dispose();
});

test('worker prioritizes changes and completion ahead of queued analysis and compilation', async () => {
    const scheduled = [];
    const methods = [];
    const responses = [];
    const queue = new RequestQueue(async payload => { methods.push(payload.method); return {}; },
        response => responses.push(response), callback => scheduled.push(callback));
    queue.enqueue({ id: 1, payload: { method: 'compile', exampleId: 'x' } });
    queue.enqueue({ id: 2, payload: { method: 'analyze', uri: 'a' } });
    queue.enqueue({ id: 3, payload: { method: 'complete', uri: 'a' } });
    queue.enqueue({ id: 4, payload: { method: 'change', uri: 'a' } });
    while (scheduled.length) { scheduled.shift()(); await Promise.resolve(); }
    assert.deepEqual(methods, ['change', 'complete', 'analyze', 'compile']);
    assert.deepEqual(responses.map(response => response.id), [4, 3, 2, 1]);
});

test('worker coalesces obsolete background requests without dropping another document', async () => {
    const scheduled = [];
    const requests = [];
    const responses = [];
    const queue = new RequestQueue(async payload => { requests.push(payload); return {}; },
        response => responses.push(response), callback => scheduled.push(callback));
    queue.enqueue({ id: 1, payload: { method: 'analyze', uri: 'a', version: 1 } });
    queue.enqueue({ id: 2, payload: { method: 'analyze', uri: 'b', version: 1 } });
    queue.enqueue({ id: 3, payload: { method: 'analyze', uri: 'a', version: 2 } });
    while (scheduled.length) { scheduled.shift()(); await Promise.resolve(); }
    assert.deepEqual(requests.map(request => [request.uri, request.version]), [['b', 1], ['a', 2]]);
    assert.deepEqual(responses[0], { type: 'response', id: 1, cancelled: true });
});

test('cancelling active C# work suppresses publication while maintaining serial dispatch', async () => {
    const scheduled = [];
    const current = deferred();
    const started = [];
    const responses = [];
    const queue = new RequestQueue(payload => {
        started.push(payload.method);
        return payload.method === 'compile' ? current.promise : Promise.resolve({});
    }, response => responses.push(response), callback => scheduled.push(callback));
    queue.enqueue({ id: 1, payload: { method: 'compile', exampleId: 'x' } });
    scheduled.shift()();
    queue.enqueue({ id: 2, payload: { method: 'complete', uri: 'a' } });
    queue.cancel(1);
    assert.deepEqual(started, ['compile']);
    current.resolve({ success: true });
    await Promise.resolve();
    scheduled.shift()();
    await Promise.resolve();
    assert.deepEqual(started, ['compile', 'complete']);
    assert.deepEqual(responses.map(response => response.id), [2]);
});

test('incremental replacement uses UTF-16 offsets and preserves CRLF and Unicode', () => {
    const before = 'one\r\n😀two\r\nthree';
    const after = 'one\r\n😀две\r\nthree';
    const changes = minimalChange(before, after);
    assert.deepEqual(changes, [{ rangeOffset: 7, rangeLength: 3, text: 'две' }]);
    const change = changes[0];
    assert.equal(before.slice(0, change.rangeOffset) + change.text + before.slice(change.rangeOffset + change.rangeLength), after);
    assert.deepEqual(minimalChange(after, after), []);
    assert.deepEqual(minimalChange('😀', '😁'), [{ rangeOffset: 0, rangeLength: 2, text: '😁' }]);
    assert.deepEqual(minimalChange('𐀀', '🀀'), [{ rangeOffset: 0, rangeLength: 2, text: '🀀' }]);
    assert.equal(minimalChange('a😀b', 'a😁b')[0].text.isWellFormed(), true);
});

test('typing while a change is in flight sends the newest snapshot instead of every intervening version', async () => {
    const state = example('abc');
    const model = state.files[0].model;
    const first = deferred();
    const calls = [];
    const sync = new ExampleSynchronizer(state, payload => {
        calls.push(payload);
        return calls.length === 1 ? first.promise : Promise.resolve({ version: payload.version, projectVersion: 3 });
    });
    model.set('abcd');
    const flush = sync.flush();
    assert.equal(calls.length, 1);
    model.set('abcde');
    model.set('abcdef');
    first.resolve({ version: 2, projectVersion: 2 });
    await flush;
    assert.equal(calls.length, 2);
    assert.equal(calls[1].baseVersion, 2);
    assert.equal(calls[1].version, 4);
    assert.deepEqual(calls[1].changes, [{ rangeOffset: 4, rangeLength: 0, text: 'ef' }]);
    assert.equal(state.files[0].remoteText, 'abcdef');
    assert.equal(state.projectVersion, 3);
});

test('lost change acknowledgement recovers with the same-version full snapshot', async () => {
    const state = example('abc');
    state.files[0].model.set('abcd');
    const calls = [];
    const sync = new ExampleSynchronizer(state, async payload => {
        calls.push(payload);
        return calls.length === 1 ? { stale: true, resync: true, version: 2, projectVersion: 2 }
            : { version: 2, projectVersion: 2 };
    });
    await sync.flush();
    assert.equal(calls[1].version, 2);
    assert.equal(calls[1].baseVersion, 2);
    assert.equal(calls[1].text, 'abcd');
    assert.equal(state.files[0].remoteVersion, 2);
});

test('failed synchronization can be retried without losing the edit', async () => {
    const state = example('abc');
    state.files[0].model.set('abcd');
    let count = 0;
    const sync = new ExampleSynchronizer(state, async payload => {
        if (++count === 1) throw new Error('transport lost');
        return { version: payload.version, projectVersion: 2 };
    });
    await assert.rejects(sync.flush(), /transport lost/);
    assert.equal(state.files[0].remoteVersion, 1);
    await sync.flush();
    assert.equal(state.files[0].remoteText, 'abcd');
});

test('results are invalidated by sibling-file edits even when the current model version is unchanged', () => {
    const state = example();
    const file = state.files[0];
    const response = { uri: file.uri, version: 1, projectVersion: 1 };
    assert.equal(isCurrentResponse(response, file, 1, 0), true);
    state.epoch++;
    assert.equal(isCurrentResponse(response, file, 1, 0), false);
    state.projectVersion++;
    assert.equal(isCurrentResponse(response, file, 1, 1), false);
});

test('completion snippets preserve literal Akbura interpolation and place caret inside the inserted value', () => {
    assert.equal(completionSnippet('Width=""', 1), 'Width="$0"');
    assert.equal(completionSnippet('${value}'), '\\${value\\}$0');
    assert.equal(completionSnippet('C:\\Temp'), 'C:\\\\Temp$0');
});

test('stale visible completion lists lose all source-coordinate edits before acceptance and requery once', () => {
    const state = example();
    const file = state.files[0];
    const item = { additionalTextEdits: [{ range: { startLineNumber: 1 }, text: 'using Test;\n' }] };
    const calls = [];
    const guard = new CompletionEditGuard(() => true, () => calls.push('hide'), value => calls.push(value));
    guard.publish(file, [item]);
    guard.invalidate(state);
    assert.deepEqual(item.additionalTextEdits, []);
    assert.deepEqual(calls, ['hide', file]);
    guard.invalidate(state);
    assert.equal(calls.length, 2);
});

test('normal completion acceptance hides the widget before edits and does not trigger a second popup', () => {
    const state = example();
    const item = { additionalTextEdits: [{ text: 'using Test;\n' }] };
    const guard = new CompletionEditGuard(() => false, () => assert.fail('Widget is already hidden'),
        () => assert.fail('Normal acceptance must not requery'));
    guard.publish(state.files[0], [item]);
    guard.invalidate(state);
    assert.deepEqual(item.additionalTextEdits, []);
});

test('semantic tokens are split across CRLF lines and overlapping fallback spans are removed', () => {
    const model = new TextModel('/*aa\r\nbb*/\r\n<Button>');
    const encoded = Array.from(encodeSemanticTokens(model, [
        { start: 0, length: 10, kind: 'Comment' },
        { start: 0, length: 10, kind: 'EmbeddedCSharp' },
        { start: 13, length: 6, kind: 'Component' },
    ]));
    const comment = semanticTokenTypes.indexOf('comment');
    const component = semanticTokenTypes.indexOf('class');
    assert.deepEqual(encoded, [0, 0, 4, comment, 0, 1, 0, 4, comment, 0, 1, 1, 6, component, 0]);
    assert.deepEqual(rangeFromOffsets(model, 13, 6), { startLineNumber: 3, startColumn: 2, endLineNumber: 3, endColumn: 8 });
});
