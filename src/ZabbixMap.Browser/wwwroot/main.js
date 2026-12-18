import { dotnet } from './_framework/dotnet.js'

// localStorage for the app: settings and saved credentials survive reloads and debug sessions.
globalThis.zbxStorage = {
    get: key => globalThis.localStorage.getItem(key),
    set: (key, value) => globalThis.localStorage.setItem(key, value),
    remove: key => globalThis.localStorage.removeItem(key),
};

const runtime = await dotnet
    .withDiagnosticTracing(false)
    .withApplicationArgumentsFromQuery()
    .create();

const config = runtime.getConfig();
await runtime.runMain(config.mainAssemblyName, [globalThis.location.href]);
