// Oracle WebGL transport: browser-native text WebSocket. Unity polls the queue
// through the .jslib functions; no managed callbacks or worker threads.
mergeInto(LibraryManager.library, {
  $OracleWs: {
    next: 1,
    entries: {},
    encoder: function () { return new TextEncoder(); },
    errorBytes: function (entry) {
      return OracleWs.encoder().encode(entry ? (entry.error || entry.reason || "") : "WebSocket handle is no longer valid.");
    }
  },

  OracleWsOpen__deps: ['$OracleWs'],
  OracleWsOpen: function (urlPtr) {
    var url = UTF8ToString(urlPtr);
    var id = OracleWs.next++;
    var entry = { socket: null, queue: [], queuedBytes: 0, error: "", reason: "", code: 0, failed: false };
    OracleWs.entries[id] = entry;
    try {
      if (typeof location !== "undefined" && location.protocol === "https:" && url.indexOf("ws:") === 0)
        throw new Error("HTTPS page requires a TLS WebSocket (wss://), not ws://.");

      var ws = new WebSocket(url);
      entry.socket = ws;
      ws.onmessage = function (event) {
        if (entry.failed) return;
        if (typeof event.data !== "string") {
          entry.failed = true;
          entry.error = "Unexpected binary WebSocket message; Oracle expects JSON text.";
          ws.close(4000, "Invalid message type");
          return;
        }
        var data = OracleWs.encoder().encode(event.data);
        // Prevent unbounded buffering if a tab stalls or receives an oversized message.
        if (data.length > 2097152 || entry.queue.length >= 1024 || entry.queuedBytes + data.length > 8388608) {
          entry.failed = true;
          entry.error = "Browser WebSocket receive queue exceeded its limit.";
          ws.close(4000, "Receive buffer limit");
          return;
        }
        entry.queue.push(data);
        entry.queuedBytes += data.length;
      };
      ws.onerror = function () {
        entry.failed = true;
        entry.error = "Browser WebSocket connection error. Check Console/Network, server port and wss:// TLS.";
      };
      ws.onclose = function (event) {
        entry.code = event.code;
        entry.reason = event.reason || "";
      };
    } catch (error) {
      entry.failed = true;
      entry.error = String(error && error.message ? error.message : error);
    }
    return id;
  },

  OracleWsState__deps: ['$OracleWs'],
  OracleWsState: function (id) {
    var entry = OracleWs.entries[id];
    return !entry || entry.failed || !entry.socket ? 3 : entry.socket.readyState;
  },

  OracleWsSend__deps: ['$OracleWs'],
  OracleWsSend: function (id, ptr, offset, length) {
    var entry = OracleWs.entries[id];
    if (!entry || !entry.socket || entry.failed || entry.socket.readyState !== 1) return 0;
    try {
      // The server expects text frames, not binary frames.
      if (entry.socket.bufferedAmount + length > 1048576)
        throw new Error("Browser WebSocket send buffer exceeded its limit.");
      var text = new TextDecoder("utf-8", { fatal: true }).decode(HEAPU8.subarray(ptr + offset, ptr + offset + length));
      entry.socket.send(text);
      return 1;
    } catch (error) {
      entry.error = String(error && error.message ? error.message : error);
      return 0;
    }
  },

  OracleWsNextLength__deps: ['$OracleWs'],
  OracleWsNextLength: function (id) {
    var entry = OracleWs.entries[id];
    return entry && entry.queue.length ? entry.queue[0].length : -1;
  },

  OracleWsRead__deps: ['$OracleWs'],
  OracleWsRead: function (id, ptr, capacity) {
    var entry = OracleWs.entries[id];
    if (!entry || !entry.queue.length) return -1;
    var data = entry.queue[0];
    if (capacity < data.length) return -1;
    if (data.length) HEAPU8.set(data, ptr);
    entry.queue.shift();
    entry.queuedBytes -= data.length;
    return data.length;
  },

  OracleWsCloseCode__deps: ['$OracleWs'],
  OracleWsCloseCode: function (id) {
    var entry = OracleWs.entries[id];
    return entry ? entry.code : 0;
  },

  OracleWsErrorLength__deps: ['$OracleWs'],
  OracleWsErrorLength: function (id) {
    return OracleWs.errorBytes(OracleWs.entries[id]).length;
  },

  OracleWsReadError__deps: ['$OracleWs'],
  OracleWsReadError: function (id, ptr, capacity) {
    var data = OracleWs.errorBytes(OracleWs.entries[id]);
    var count = Math.min(capacity, data.length);
    if (count) HEAPU8.set(data.subarray(0, count), ptr);
    return count;
  },

  OracleWsRelease__deps: ['$OracleWs'],
  OracleWsRelease: function (id) {
    var entry = OracleWs.entries[id];
    if (!entry) return;
    var ws = entry.socket;
    if (ws) {
      ws.onmessage = null;
      ws.onerror = null;
      ws.onclose = null;
      if (ws.readyState < 2) {
        try { ws.close(1000, "Client disconnected"); } catch (error) { /* already closing */ }
      }
    }
    delete OracleWs.entries[id];
  }
});
