// Bundle the Web SDK and the bridge, and put them in the jslib that Unity builds into a WebGL player
// Run it with `npm run build` after a change of bridge.mjs, ansekai.jslib.template or the version of @ansekai/web

import { readFileSync, writeFileSync, mkdirSync } from "node:fs";
import { dirname, join } from "node:path";
import { fileURLToPath } from "node:url";

import { build } from "esbuild";

const here = dirname(fileURLToPath(import.meta.url));
const version = JSON.parse(readFileSync(join(here, "node_modules/@ansekai/web/package.json"), "utf8")).version;

const bundled = await build({
  entryPoints: [join(here, "entry.mjs")],
  bundle: true,
  write: false,
  format: "iife",
  globalName: "AnsekaiBundleExports",
  platform: "browser",
  // The compiler of Emscripten reads a jslib with a parser that is older than the browsers are
  target: "es2017",
  minify: true,
  legalComments: "none",
  define: { __WEB_VERSION__: JSON.stringify(version) },
});

let code = bundled.outputFiles[0].text.trim();

// Emscripten reads {{{ }}} and lines that start with # in a jslib as its own, the bundle has none of them
if (code.includes("{{{") || /(^|\n)\s*#/.test(code)) {
  throw new Error("the bundle holds text that the preprocessor of Emscripten would take for its own");
}

const template = readFileSync(join(here, "ansekai.jslib.template"), "utf8");
const output = template.replace("//__BUNDLE__", () => code + "\n    return AnsekaiBundleExports;");
const target = join(here, "..", "Runtime", "Plugins", "WebGL", "ansekai.jslib");

mkdirSync(dirname(target), { recursive: true });
writeFileSync(target, output);
console.log(`ansekai.jslib: ${(output.length / 1024).toFixed(0)} KB with @ansekai/web ${version}`);
