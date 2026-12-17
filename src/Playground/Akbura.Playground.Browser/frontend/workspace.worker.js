import { RequestQueue } from './request-queue.mjs';

const dispatch = (async () => {
    const runtimeUrl = new URL('../_framework/dotnet.js', import.meta.url).href;
    const { dotnet } = await import(runtimeUrl);
    const runtime = await dotnet.create();
    const exports = await runtime.getAssemblyExports(runtime.getConfig().mainAssemblyName);
    // This runtime owns language services only. Running Main would start Avalonia in the worker.
    return exports.Akbura.Playground.Browser.Workspace.WorkspaceBridge.Dispatch;
})();

dispatch.catch(error => self.postMessage({ type: 'fatal', error: error?.message ?? String(error), stack: error?.stack }));
const queue = new RequestQueue(async payload => {
    const invoke = await dispatch;
    return JSON.parse(await invoke(JSON.stringify(payload)));
}, response => self.postMessage(response));

self.addEventListener('message', ({ data }) => {
    if (data?.type === 'cancel') queue.cancel(data.id);
    else if (data?.type === 'request') queue.enqueue(data);
});
