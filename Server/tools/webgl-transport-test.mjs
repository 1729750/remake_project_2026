// Run from the repository root: node Server/tools/webgl-transport-test.mjs
// Browser WebSocket/heap mock for the Unity .jslib bridge; no live server traffic.
import assert from "node:assert/strict";
import fs from "node:fs";
import vm from "node:vm";

const library = {};
const heap = new Uint8Array(65536);
const urls = new Map();
const encoder = new TextEncoder();
const decoder = new TextDecoder();

class MockWebSocket {
  static instances = [];
  constructor(url) {
    this.url = url;
    this.readyState = 0;
    this.bufferedAmount = 0;
    this.sent = [];
    MockWebSocket.instances.push(this);
  }
  send(text) { this.sent.push(text); }
  close(code, reason) { this.readyState = 3; this.onclose?.({code, reason}); }
}
const context = vm.createContext({
  TextEncoder, TextDecoder,
  HEAPU8: heap,
  WebSocket: MockWebSocket,
  location: {protocol: "http:"},
  LibraryManager: {library},
  mergeInto: (target, values) => Object.assign(target, values),
  UTF8ToString: ptr => urls.get(ptr)
});
const plugin = new URL("../../Assets/Plugins/WebGL/OracleWebSocket.jslib", import.meta.url);
vm.runInContext(fs.readFileSync(process.argv[2] ?? plugin, "utf8"), context);
context.OracleWs = library.$OracleWs;

function open(url) {
  urls.set(1, url);
  return library.OracleWsOpen(1);
}
const id = open("ws://localhost:7777/ws");
assert.equal(library.OracleWsState(id), 0);
const socket = MockWebSocket.instances.at(-1);
socket.readyState = 1;
assert.equal(library.OracleWsState(id), 1);

const message = '{"type":"welcome","text":"한글 카드"}';
const bytes = encoder.encode(message);
heap.set(bytes, 100);
assert.equal(library.OracleWsSend(id, 100, 0, bytes.length), 1);
assert.equal(socket.sent[0], message);

const id2 = open("ws://localhost:8080/ws");
const socket2 = MockWebSocket.instances.at(-1);
socket2.readyState = 1;
socket.onmessage({data: message});
socket.onmessage({data: ""});
socket2.onmessage({data: '{"type":"pong"}'});
assert.equal(library.OracleWsNextLength(id), bytes.length);
assert.equal(library.OracleWsRead(id, 200, bytes.length - 1), -1);
assert.equal(library.OracleWsRead(id, 200, bytes.length), bytes.length);
assert.equal(decoder.decode(heap.subarray(200, 200 + bytes.length)), message);
assert.equal(library.OracleWsNextLength(id), 0);
assert.equal(library.OracleWsRead(id, 0, 0), 0);
assert.equal(library.OracleWsNextLength(id), -1);
assert.equal(library.OracleWsNextLength(id2), 15);

socket2.onmessage({data: "before close"});
socket2.close(1000, "done");
assert.equal(library.OracleWsState(id2), 3);
assert.equal(library.OracleWsCloseCode(id2), 1000);
assert.equal(library.OracleWsRead(id2, 300, 100), 15);
assert.equal(library.OracleWsRead(id2, 300, 100), 12);
assert.equal(library.OracleWsNextLength(id2), -1);

socket.bufferedAmount = 1048576;
assert.equal(library.OracleWsSend(id, 100, 0, bytes.length), 0);
assert.ok(library.OracleWsErrorLength(id) > 0);
library.OracleWsRelease(id);
assert.equal(library.OracleWsState(id), 3);
assert.equal(context.OracleWs.entries[id], undefined);
library.OracleWsRelease(id2);

context.location.protocol = "https:";
const blocked = open("ws://localhost:7777/ws");
assert.equal(library.OracleWsState(blocked), 3);
const errorLength = library.OracleWsErrorLength(blocked);
assert.ok(errorLength > 0);
assert.equal(library.OracleWsReadError(blocked, 500, errorLength), errorLength);
assert.match(decoder.decode(heap.subarray(500, 500 + errorLength)), /wss:\/\//);
library.OracleWsRelease(blocked);
const secure = open("wss://localhost/ws");
assert.equal(library.OracleWsState(secure), 0);
library.OracleWsRelease(secure);

context.location.protocol = "http:";
const oversized = open("ws://localhost:7777/ws");
const largeSocket = MockWebSocket.instances.at(-1);
largeSocket.readyState = 1;
largeSocket.onmessage({data: "x".repeat(2097153)});
assert.equal(library.OracleWsState(oversized), 3);
assert.equal(library.OracleWsNextLength(oversized), -1);
library.OracleWsRelease(oversized);
assert.equal(Object.keys(context.OracleWs.entries).length, 0);
console.log("WebGL WebSocket bridge tests passed (mock browser).");
