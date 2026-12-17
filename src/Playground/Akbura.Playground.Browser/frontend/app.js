import * as monaco from 'monaco-editor/editor/editor.api.js';
import './monaco-features.js';
import { registerAkburaLanguages } from './akbura-language.js';
import { WorkspaceClient } from './worker-client.mjs';
import { ExampleSynchronizer, isCurrentResponse, reconnectExamples } from './document-sync.mjs';
import { completionSnippet, encodeSemanticTokens, rangeFromOffsets, semanticTokenTypes } from './editor-protocol.mjs';
import { CompletionEditGuard } from './completion-edit-guard.mjs';

self.MonacoEnvironment = {
    getWorker: () => new Worker(new URL('./editor.worker.js', import.meta.url), { type: 'module', name: 'monaco-editor' }),
};

const elements = Object.fromEntries(['example', 'file', 'editor', 'editor-loading', 'preview-status', 'preview-diagnostics',
    'language-status', 'cursor-position', 'diagnostic-count', 'run', 'restart', 'splitter', 'panes'].map(id => [id, document.getElementById(id)]));
const disposables = registerAkburaLanguages(monaco);
const semanticChanged = new monaco.Emitter();
const completionMetadata = new WeakMap();
const files = new Map();
let examples = [];
let activeExample;
let activeFile;
let disposed = false;
let previewTimer;
let analysisTimer;
let synchronizationTimer;
let previewRequest;
let previewGeneration = 0;
let completionRetryTimer;

let client;
let workspaceReady = false;
let previewRuntime;
let analysisRequest;
const editor = monaco.editor.create(elements.editor, {
    model: null, theme: 'akbura-dark', automaticLayout: true, readOnly: true,
    fontFamily: "'Cascadia Code', 'SFMono-Regular', Consolas, 'Liberation Mono', monospace",
    fontSize: 14, lineHeight: 22, padding: { top: 14, bottom: 14 },
    minimap: { enabled: false }, scrollBeyondLastLine: false,
    smoothScrolling: true, cursorSmoothCaretAnimation: 'off', tabSize: 4, insertSpaces: true,
    renderWhitespace: 'selection', quickSuggestionsDelay: 120,
    wordBasedSuggestions: 'off', suggest: { showWords: false, preview: false },
    'semanticHighlighting.enabled': true, ariaLabel: 'Akbura source code editor',
});
const completionEditGuard = new CompletionEditGuard(
    file => file === activeFile && !!editor.getDomNode()?.querySelector('.suggest-widget.visible'),
    () => editor.trigger('akbura', 'hideSuggestWidget', {}),
    file => {
        clearTimeout(completionRetryTimer);
        completionRetryTimer = setTimeout(() => {
            if (!disposed && activeFile === file && editor.hasTextFocus()) {
                editor.trigger('akbura', 'editor.action.triggerSuggest', {});
            }
        }, 120);
    });

function reportError(error) {
    if (disposed || !workspaceReady || error?.name === 'AbortError') return;
    if (error?.name === 'TimeoutError') elements.restart.hidden = false;
    console.error(error);
    elements['language-status'].textContent = error?.message ?? String(error);
    elements['language-status'].dataset.state = 'error';
}

function showPreviewDiagnostics(messages) {
    elements['preview-diagnostics'].textContent = messages.join('\n');
    elements['preview-diagnostics'].hidden = messages.length === 0;
}

function cancellationSignal(token) {
    const controller = new AbortController();
    if (token?.isCancellationRequested) controller.abort();
    const subscription = token?.onCancellationRequested(() => controller.abort());
    return { signal: controller.signal, dispose: () => subscription?.dispose() };
}

async function requestForFile(file, payload, { token, signal } = {}) {
    if (!workspaceReady || disposed) return null;
    const version = file.model.getVersionId();
    const epoch = file.example.epoch;
    const cancellation = cancellationSignal(token);
    try {
        await file.example.synchronizer.flush();
        if (!workspaceReady || disposed || signal?.aborted || cancellation.signal.aborted || file.model.isDisposed() ||
            file.model.getVersionId() !== version || file.example.epoch !== epoch) return null;
        const response = await client.request({ ...payload, uri: file.uri, version, projectVersion: file.example.projectVersion },
            { signal: signal ?? cancellation.signal });
        if (!workspaceReady || disposed || !isCurrentResponse(response, file, version, epoch)) return null;
        if (response.error) throw new Error(response.error);
        return response;
    } catch (error) {
        reportError(error);
        return null;
    } finally {
        cancellation.dispose();
    }
}

function toCompletionItem(file, native, response) {
    const model = file.model;
    const range = rangeFromOffsets(model, native.range.start, native.range.length);
    if (range.startLineNumber !== range.endLineNumber) return null;
    const item = {
        label: native.label, kind: monaco.languages.CompletionItemKind[native.kind] ?? monaco.languages.CompletionItemKind.Text,
        detail: native.detail, filterText: native.filterText, sortText: native.sortText,
        range, insertText: completionSnippet(native.insertText, native.caretOffsetFromEnd),
        insertTextRules: monaco.languages.CompletionItemInsertTextRule.InsertAsSnippet,
        additionalTextEdits: (native.additionalTextEdits ?? []).map(edit => ({
            range: rangeFromOffsets(model, edit.start, edit.length), text: edit.text,
        })),
        command: native.triggerCompletionAfterInsert ? { id: 'akbura.triggerSuggest', title: 'Continue completion' } : undefined,
    };
    completionMetadata.set(item, { file, completionId: response.completionId, itemId: native.id,
        version: response.version, epoch: file.example.epoch });
    return item;
}

disposables.push(monaco.editor.registerCommand('akbura.triggerSuggest', () => {
    setTimeout(() => { if (!disposed) editor.trigger('akbura', 'editor.action.triggerSuggest', {}); }, 0);
}));

for (const language of ['akbura', 'akcss']) {
    disposables.push(monaco.languages.registerCompletionItemProvider(language, {
        triggerCharacters: ['<', '.', ':', ' ', '@', '$', '{', '/', '-', '"', "'"],
        async provideCompletionItems(model, position, context, token) {
            const file = files.get(model.uri.toString());
            if (!file) return { suggestions: [] };
            const response = await requestForFile(file, {
                method: 'complete', position: model.getOffsetAt(position), triggerCharacter: context.triggerCharacter,
                isExplicit: context.triggerKind === monaco.languages.CompletionTriggerKind.Invoke,
                isIncomplete: context.triggerKind === monaco.languages.CompletionTriggerKind.TriggerForIncompleteCompletions,
            }, { token });
            if (!response) return { suggestions: [] };
            const suggestions = response.items.map(item => toCompletionItem(file, item, response)).filter(Boolean);
            const editGuard = completionEditGuard.publish(file, suggestions);
            return {
                suggestions,
                // Requery after typing so import edits and canonical ranges keep their exact source version.
                incomplete: true,
                dispose: () => editGuard.dispose(),
            };
        },
        async resolveCompletionItem(item, token) {
            const metadata = completionMetadata.get(item);
            if (!metadata || metadata.file.model.getVersionId() !== metadata.version ||
                metadata.file.example.epoch !== metadata.epoch) return item;
            const response = await requestForFile(metadata.file, {
                method: 'resolveCompletion', completionId: metadata.completionId, itemId: metadata.itemId,
            }, { token });
            if (response?.item) {
                // Canonical edits are supplied up front; resolution only adds plain-text documentation.
                item.documentation = response.item.documentation;
                item.detail = response.item.detail ?? item.detail;
            }
            return item;
        },
    }));
    disposables.push(monaco.languages.registerHoverProvider(language, {
        async provideHover(model, position, token) {
            const file = files.get(model.uri.toString());
            if (!file) return null;
            const response = await requestForFile(file, { method: 'hover', position: model.getOffsetAt(position) }, { token });
            if (!response?.hover) return null;
            const hover = response.hover;
            return { range: rangeFromOffsets(model, hover.start, hover.length), contents: [{
                value: '```text\n' + hover.text.replace(/```/g, '` ` `') + '\n```', isTrusted: false, supportHtml: false,
            }] };
        },
    }));
    disposables.push(monaco.languages.registerDocumentSemanticTokensProvider(language, {
        getLegend: () => ({ tokenTypes: semanticTokenTypes, tokenModifiers: [] }),
        onDidChange: semanticChanged.event,
        async provideDocumentSemanticTokens(model, _lastResultId, token) {
            const file = files.get(model.uri.toString());
            if (!file) return null;
            const cached = file.analysis;
            const response = cached && cached.version === model.getVersionId() &&
                cached.projectVersion === file.example.projectVersion && file.remoteVersion === model.getVersionId()
                ? cached : await requestForFile(file, { method: 'classify' }, { token });
            if (!response) return null;
            return { data: encodeSemanticTokens(model, response.tokens) };
        },
        releaseDocumentSemanticTokens() {},
    }));
}

async function refreshAnalysis(example) {
    const request = new AbortController();
    analysisRequest = request;
    for (const file of example.files) {
        const response = await requestForFile(file, { method: 'analyze' }, { signal: request.signal });
        if (request.signal.aborted || disposed) return;
        if (!response) continue;
        file.analysis = response;
        const markers = response.markers.map(marker => ({
            ...rangeFromOffsets(file.model, marker.start, marker.length),
            message: marker.message, code: marker.code, source: 'Akbura',
            severity: monaco.MarkerSeverity[marker.severity] ?? monaco.MarkerSeverity.Hint,
        }));
        monaco.editor.setModelMarkers(file.model, 'akbura', markers);
        if (file === activeFile) updateDiagnosticCount();
    }
    if (!disposed) semanticChanged.fire();
}

function updateDiagnosticCount() {
    if (!activeFile) return;
    const markers = monaco.editor.getModelMarkers({ owner: 'akbura', resource: activeFile.model.uri });
    const errors = markers.filter(marker => marker.severity === monaco.MarkerSeverity.Error).length;
    const warnings = markers.filter(marker => marker.severity === monaco.MarkerSeverity.Warning).length;
    elements['diagnostic-count'].textContent = `${errors} errors · ${warnings} warnings`;
}

function scheduleAnalysis(example) {
    clearTimeout(analysisTimer);
    analysisRequest?.abort();
    if (!workspaceReady) return;
    analysisTimer = setTimeout(() => { void refreshAnalysis(example).catch(reportError); }, 280);
}

async function startPreviewRuntime() {
    let resolveReady;
    let rejectReady;
    const ready = new Promise((resolve, reject) => { resolveReady = resolve; rejectReady = reject; });
    const runtimeUrl = new URL('../_framework/dotnet.js', import.meta.url).href;
    const { dotnet } = await import(runtimeUrl);
    if (disposed) throw new DOMException('The playground was closed.', 'AbortError');
    const runtime = await dotnet.create();
    runtime.setModuleImports('playground', { reportPreviewReady: resolveReady });
    const exports = await runtime.getAssemblyExports(runtime.getConfig().mainAssemblyName);
    const timeout = setTimeout(() => rejectReady(new Error('The preview runtime did not become ready.')), 90_000);
    try {
        void runtime.runMain(runtime.getConfig().mainAssemblyName, []).catch(rejectReady);
        await ready;
        return exports.Akbura.Playground.Browser.PreviewBridge;
    } finally { clearTimeout(timeout); }
}

function schedulePreview(delay = 500) {
    if (!workspaceReady) return;
    clearTimeout(previewTimer);
    previewRequest?.abort();
    previewGeneration++;
    elements['preview-status'].textContent = 'Pending…';
    previewTimer = setTimeout(() => { void refreshPreview(); }, delay);
}

async function refreshPreview() {
    const example = activeExample;
    if (!example || disposed) return;
    previewRequest?.abort();
    const request = new AbortController();
    previewRequest = request;
    const generation = ++previewGeneration;
    const epoch = example.epoch;
    const isCurrent = () => !disposed && !request.signal.aborted && activeExample === example &&
        example.epoch === epoch && generation === previewGeneration;
    try {
        await example.synchronizer.flush();
        if (!isCurrent()) return;
        elements['preview-status'].textContent = 'Compiling…';
        const response = await client.request({ method: 'compile', exampleId: example.id, projectVersion: example.projectVersion },
            { signal: request.signal, timeout: 120_000 });
        if (!isCurrent() || response.stale || response.projectVersion !== example.projectVersion) return;
        if (response.error) throw new Error(response.error);
        showPreviewDiagnostics(response.diagnostics);
        if (!response.success) {
            elements['preview-status'].textContent = 'Compile failed';
            return;
        }
        const bridge = await previewRuntime;
        if (!isCurrent()) return;
        const error = await bridge.ShowPreview(response.imageBase64, response.componentTypeName);
        if (!isCurrent()) return;
        if (error) throw new Error(error);
        elements['preview-status'].textContent = 'Updated';
    } catch (error) {
        if (isCurrent() && error?.name !== 'AbortError') {
            if (error?.name === 'TimeoutError') elements.restart.hidden = false;
            elements['preview-status'].textContent = 'Preview failed';
            showPreviewDiagnostics([error?.message ?? String(error)]);
            console.error(error);
        }
    }
}

function selectFile(file) {
    if (activeFile) activeFile.viewState = editor.saveViewState();
    activeFile = file;
    editor.setModel(file.model);
    if (file.viewState) editor.restoreViewState(file.viewState);
    elements.file.value = file.uri;
    if (workspaceReady) showLanguage();
    updateDiagnosticCount();
    scheduleAnalysis(file.example);
    editor.focus();
}

function selectExample(example) {
    activeExample = example;
    elements.example.value = example.id;
    elements.file.replaceChildren(...example.files.map(file => new Option(file.path, file.uri)));
    selectFile(example.files.find(file => file.uri === example.entryUri) ?? example.files[0]);
    if (workspaceReady) showPreviewDiagnostics([]);
    const selection = example;
    void previewRuntime.then(bridge => {
        if (!disposed && activeExample === selection) return bridge.ClearPreview();
    }).catch(() => {});
    schedulePreview(0);
}

function showLanguage() {
    elements['language-status'].textContent = activeFile.language === 'akcss' ? 'AKCSS' : 'Akbura';
    elements['language-status'].dataset.state = 'ready';
}

function disconnectWorkspace(error) {
    workspaceReady = false;
    clearTimeout(previewTimer);
    clearTimeout(analysisTimer);
    clearTimeout(synchronizationTimer);
    clearTimeout(completionRetryTimer);
    previewRequest?.abort();
    analysisRequest?.abort();
    for (const example of examples) {
        example.synchronizer.dispose();
        example.epoch++;
    }
    client?.dispose();
    client = undefined;
    elements.run.disabled = true;
    if (disposed) return;
    elements.restart.hidden = !error;
    elements['language-status'].dataset.state = error ? 'error' : 'loading';
    elements['language-status'].textContent = error ? 'Workspace offline' : 'Loading workspace…';
    elements['preview-status'].textContent = error ? 'Offline' : 'Starting…';
    showPreviewDiagnostics(error ? [error.message] : []);
    if (!activeFile) elements['editor-loading'].textContent = error
        ? 'The language workspace could not start. Use Restart workspace to retry.'
        : 'Preparing language services…';
}

async function initializeEditor() {
    disconnectWorkspace();
    try {
        const connection = new WorkspaceClient(new Worker(new URL('./workspace.worker.js', import.meta.url), {
            type: 'module', name: 'akbura-workspaces',
        }), error => {
            if (client === connection) disconnectWorkspace(error);
        });
        client = connection;
        const result = await connection.request({ method: 'initialize' }, { timeout: 120_000 });
        if (disposed || client !== connection) return;
        if (result.error) throw new Error(result.error);
        // Start Avalonia only once, after worker downloads finish. A recovered worker
        // sends fresh assemblies to the existing UI while Monaco retains its models.
        if (!previewRuntime) {
            previewRuntime = startPreviewRuntime();
            previewRuntime.catch(error => {
                if (!disposed) {
                    elements['preview-status'].textContent = 'Preview unavailable';
                    showPreviewDiagnostics([error.message]);
                }
            });
        }
        workspaceReady = true;
        elements.run.disabled = false;
        if (activeFile) {
            reconnectExamples(examples, result.examples, payload => connection.request(payload));
            showLanguage();
            scheduleAnalysis(activeExample);
            schedulePreview(0);
            editor.focus();
            return;
        }
        examples = result.examples;
        for (const example of examples) {
            example.epoch = 0;
            for (const file of example.files) {
                file.example = example;
                file.model = monaco.editor.createModel(file.text, file.language, monaco.Uri.parse(file.uri));
                file.model.updateOptions({ tabSize: 4, insertSpaces: true });
                // Mixed-EOL resources can be normalized by Monaco. Give the normalized snapshot a new version.
                if (file.model.getValue() !== file.text) {
                    file.model.setValue(file.model.getValue());
                    example.epoch++;
                }
                files.set(file.model.uri.toString(), file);
                disposables.push(file.model.onDidChangeContent(() => {
                    example.epoch++;
                    completionEditGuard.invalidate(example);
                    for (const sibling of example.files) {
                        if (sibling.analysis?.markers?.length) monaco.editor.setModelMarkers(sibling.model, 'akbura', []);
                        sibling.analysis = undefined;
                    }
                    if (example === activeExample) updateDiagnosticCount();
                    if (!workspaceReady) return;
                    clearTimeout(synchronizationTimer);
                    synchronizationTimer = setTimeout(() => { void example.synchronizer.flush().catch(reportError); }, 25);
                    scheduleAnalysis(example);
                    if (example === activeExample) schedulePreview();
                }));
            }
            example.synchronizer = new ExampleSynchronizer(example, payload => connection.request(payload));
        }
        elements.example.replaceChildren(...examples.map(example => new Option(example.name, example.id)));
        elements.example.disabled = false;
        elements.file.disabled = false;
        editor.updateOptions({ readOnly: false });
        elements['editor-loading'].remove();
        selectExample(examples[0]);
    } catch (error) {
        if (!disposed && error?.name !== 'AbortError') disconnectWorkspace(error);
    }
}

elements.example.addEventListener('change', () => selectExample(examples.find(example => example.id === elements.example.value)));
elements.file.addEventListener('change', () => selectFile(activeExample.files.find(file => file.uri === elements.file.value)));
elements.restart.addEventListener('click', () => { void initializeEditor(); });
elements.run.addEventListener('click', () => schedulePreview(0));
editor.addCommand(monaco.KeyMod.CtrlCmd | monaco.KeyCode.Enter, () => schedulePreview(0));
disposables.push(editor.onDidChangeCursorPosition(event => {
    elements['cursor-position'].textContent = `Ln ${event.position.lineNumber}, Col ${event.position.column}`;
}));

function setupSplitter() {
    const narrow = matchMedia('(max-width: 759px)');
    let share = 50;
    const apply = value => {
        share = Math.min(80, Math.max(20, value));
        elements.panes.style.setProperty('--editor-share', `${share}%`);
        elements.splitter.setAttribute('aria-valuenow', String(Math.round(share)));
    };
    const updateOrientation = () => elements.splitter.setAttribute('aria-orientation', narrow.matches ? 'horizontal' : 'vertical');
    updateOrientation();
    narrow.addEventListener('change', updateOrientation);
    let dragging = false;
    elements.splitter.addEventListener('pointerdown', event => {
        dragging = true;
        elements.splitter.setPointerCapture(event.pointerId);
        event.preventDefault();
    });
    elements.splitter.addEventListener('pointermove', event => {
        if (!dragging) return;
        const bounds = elements.panes.getBoundingClientRect();
        apply(100 * (narrow.matches ? (event.clientY - bounds.top) / bounds.height : (event.clientX - bounds.left) / bounds.width));
    });
    elements.splitter.addEventListener('pointerup', () => { dragging = false; });
    elements.splitter.addEventListener('pointercancel', () => { dragging = false; });
    elements.splitter.addEventListener('keydown', event => {
        const backward = narrow.matches ? 'ArrowUp' : 'ArrowLeft';
        const forward = narrow.matches ? 'ArrowDown' : 'ArrowRight';
        if (event.key === backward || event.key === forward) {
            apply(share + (event.key === backward ? -3 : 3));
            event.preventDefault();
        }
    });
    disposables.push({ dispose: () => narrow.removeEventListener('change', updateOrientation) });
}

async function retireLegacyIsolationWorker() {
    if (!('serviceWorker' in navigator)) return;
    const legacyUrl = new URL('../pages-isolation.js', import.meta.url).href;
    for (const registration of await navigator.serviceWorker.getRegistrations()) {
        if ([registration.active, registration.waiting, registration.installing].some(worker => worker?.scriptURL === legacyUrl)) {
            await registration.unregister();
        }
    }
}

setupSplitter();
void retireLegacyIsolationWorker().catch(error => console.debug('Could not retire the legacy isolation worker.', error));
void initializeEditor();

addEventListener('pagehide', event => {
    if (event.persisted) return;
    disposed = true;
    disconnectWorkspace();
    for (const disposable of disposables) disposable.dispose();
    semanticChanged.dispose();
    editor.dispose();
    for (const file of files.values()) file.model.dispose();
});
