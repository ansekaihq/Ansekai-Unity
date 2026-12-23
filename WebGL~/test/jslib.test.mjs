// The generated jslib in a fake Emscripten: the pointers, the strings and the bytes that C# and the bridge hand to each other
// A real build is Unity's, this checks what can be checked without one

import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { dirname, join } from "node:path";
import test from "node:test";
import { fileURLToPath } from "node:url";
import vm from "node:vm";

const here = dirname(fileURLToPath(import.meta.url));
const source = readFileSync(join(here, "..", "..", "Runtime", "Plugins", "WebGL", "ansekai.jslib"), "utf8");

// The parts of Emscripten that a jslib uses: a heap, malloc and free, and the strings that live in the heap
function load(options = {}) {
  const heap = new Uint8Array(1 << 20);
  let top = 16;
  let library = null;
  const freed = [];

  const encoder = new TextEncoder();
  const decoder = new TextDecoder();
  // What a browser gives a page and the vm does not: the Web SDK reaches for these
  const browser = Object.fromEntries(
    ["console", "TextEncoder", "TextDecoder", "URL", "URLSearchParams", "AbortController", "AbortSignal", "setTimeout", "clearTimeout", "setInterval", "clearInterval", "queueMicrotask",
      "fetch", "Headers", "Request", "Response", "Blob", "WebSocket", "Event", "EventTarget", "DOMException", "crypto", "performance", "atob", "btoa", "ReadableStream", "WritableStream"]
      .filter((name) => name in globalThis)
      .map((name) => [name, globalThis[name]]),
  );
  const sandbox = {
    ...browser,
    HEAPU8: heap,
    LibraryManager: { library: {} },
    mergeInto: (_, added) => (library = added),
    autoAddDeps: () => {},
    lengthBytesUTF8: (text) => encoder.encode(text).length,
    stringToUTF8: (text, pointer, size) => {
      const bytes = encoder.encode(text);

      heap.set(bytes.subarray(0, size - 1), pointer);
      heap[pointer + Math.min(bytes.length, size - 1)] = 0;
    },
    UTF8ToString: (pointer) => {
      let end = pointer;

      while (heap[end] !== 0) {
        end++;
      }

      return decoder.decode(heap.subarray(pointer, end));
    },
    _malloc: (size) => {
      if (options.full?.()) {
        return 0;
      }

      const pointer = top;

      top += (size + 7) & ~7;

      return pointer;
    },
    _free: (pointer) => freed.push(pointer),
  };

  vm.createContext(sandbox);
  vm.runInContext(source, sandbox);

  // Emscripten gives the names that start with $ to the code as globals
  sandbox.AnsekaiBundle = library.$AnsekaiBundle;
  sandbox.AnsekaiHost = library.$AnsekaiHost;

  const text = (value) => {
    const bytes = encoder.encode(value);
    const pointer = sandbox._malloc(bytes.length + 1);

    heap.set(bytes, pointer);
    heap[pointer + bytes.length] = 0;

    return pointer;
  };

  return { library, heap, freed, text, read: sandbox.UTF8ToString };
}

test("the file is the one build.mjs makes, with the Web SDK inside", () => {
  assert.match(source, /ansekai_web_command/);
  assert.match(source, /ansekai_web_take_size/);
  assert.ok(!source.includes("//__BUNDLE__"), "the bundle was put in");
  assert.ok(source.length > 20000, "the Web SDK is in it");
});

test("a command goes in as JSON and comes back as JSON in the heap", async () => {
  const { library, text, read } = load();
  const options = JSON.stringify({ url: "http://127.0.0.1:1", gameKey: "key", timeoutMs: 2000 });
  const started = library.ansekai_web_command(text("start"), text(options));

  assert.match(JSON.parse(read(started)).version, /^\d+\.\d+\.\d+/);

  // Nothing happened yet, poll has nothing to say
  assert.equal(library.ansekai_web_command(text("poll"), 0), 0);

  library.ansekai_web_command(text("call"), text(JSON.stringify({ token: 7, method: "data.get", params: { key: "x" } })));

  // The call ends by itself: nothing listens on port 1
  let events = null;

  for (let tries = 0; tries < 100 && !events; tries++) {
    await new Promise((resolve) => setTimeout(resolve, 20));

    const pointer = library.ansekai_web_command(text("poll"), 0);

    events = pointer ? JSON.parse(read(pointer)).events : null;
  }

  assert.equal(events.length, 1);
  assert.equal(events[0].t, "result");
  assert.equal(events[0].token, 7);
  assert.equal(events[0].error, "network_error");
});

test("an error of a command shows in the console and never reaches C#, a full heap gives no answer and stays as it is", (t) => {
  let full = false;
  const errors = t.mock.method(console, "error", () => {});
  const { library, heap, text } = load({ full: () => full });

  library.ansekai_web_command(text("start"), text(JSON.stringify({ url: "http://127.0.0.1:1", gameKey: "key" })));
  assert.equal(library.ansekai_web_command(text("no such command"), text("{}")), 0);
  assert.equal(library.ansekai_web_command(text("protocol"), text("{broken")), 0);
  assert.equal(errors.mock.calls.length, 2);

  const name = text("protocol");
  const args = text(JSON.stringify({ module: "data" }));
  const before = heap.slice();

  full = true;
  assert.equal(library.ansekai_web_command(name, args), 0);
  assert.deepEqual(heap, before);
  assert.equal(errors.mock.calls.length, 3);
});

test("text with letters outside ASCII crosses the heap whole", () => {
  const { library, text, read } = load();

  library.ansekai_web_command(text("start"), text(JSON.stringify({ url: "http://127.0.0.1:1", gameKey: "çğış" })));

  const answer = library.ansekai_web_command(text("protocol"), text(JSON.stringify({ module: "data" })));

  assert.equal(typeof JSON.parse(read(answer)).value, "string");
});

test("bytes cross by token: put copies them out of the heap and take writes them back", () => {
  const { library, heap, text, freed } = load();

  library.ansekai_web_command(text("start"), text(JSON.stringify({ url: "http://127.0.0.1:1", gameKey: "key" })));

  const bytes = Uint8Array.from({ length: 300 }, (_, index) => (index * 7) % 256);
  const pointer = 500000;

  heap.set(bytes, pointer);
  library.ansekai_web_put(3, pointer, bytes.length);

  // The heap can change after put, the bridge holds its own copy
  heap.fill(0, pointer, pointer + bytes.length);

  assert.equal(library.ansekai_web_take_size(3), 300);
  assert.equal(library.ansekai_web_take_size(99), -1);

  const target = 600000;

  library.ansekai_web_take(3, target);
  assert.deepEqual([...heap.subarray(target, target + 300)], [...bytes]);
  assert.equal(library.ansekai_web_take_size(3), -1, "the bytes are gone after take");

  library.ansekai_web_free(1234);
  assert.deepEqual(freed, [1234]);
});
