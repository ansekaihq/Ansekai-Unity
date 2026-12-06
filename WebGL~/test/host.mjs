// The bridge as a process: the tests of the C# core run the WebGL road of the package through it, in node, against a real server
// A line of JSON in is a request and a line of JSON out is its answer, the commands are the ones the jslib hands to the bridge

import { existsSync, readFileSync, writeFileSync } from "node:fs";
import { createInterface } from "node:readline";

import * as web from "@ansekai/web";

import { createBridge } from "../bridge.mjs";

// A session that stays in a file when the test asks for one, like localStorage keeps it in a browser
function fileStorage(path) {
  const read = () => (existsSync(path) ? JSON.parse(readFileSync(path, "utf8")) : {});

  return {
    get: (key) => read()[key] ?? null,
    set: (key, value) => writeFileSync(path, JSON.stringify({ ...read(), [key]: value })),
    remove: (key) => {
      const all = read();

      delete all[key];
      writeFileSync(path, JSON.stringify(all));
    },
  };
}

const bridge = createBridge(web, { version: "test", storage: process.env.ANSEKAI_STORAGE_FILE ? fileStorage(process.env.ANSEKAI_STORAGE_FILE) : undefined });

createInterface({ input: process.stdin }).on("line", (line) => {
  const request = JSON.parse(line);
  let answer;

  try {
    if (request.op === "command") {
      answer = { result: bridge.command(request.name, request.args) };
    } else if (request.op === "put") {
      bridge.put(request.token, Buffer.from(request.b64, "base64"));
      answer = { result: null };
    } else if (request.op === "take_size") {
      answer = { result: bridge.size(request.token) };
    } else if (request.op === "take") {
      const data = bridge.take(request.token);

      answer = { b64: data ? Buffer.from(data).toString("base64") : null };
    } else {
      answer = { error: "unknown op" };
    }
  } catch (error) {
    answer = { error: String(error) };
  }

  process.stdout.write(JSON.stringify(answer) + "\n");
});
