// What the jslib bundles: the Web SDK and the bridge in one file, make() gives a bridge for one client
import * as web from "@ansekai/web";

import { createBridge } from "./bridge.mjs";

export function make(options) {
  return createBridge(web, { version: __WEB_VERSION__, ...options });
}
