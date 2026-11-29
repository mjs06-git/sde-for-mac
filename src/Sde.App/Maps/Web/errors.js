// Loaded first, so it hears every script's errors (MapLibre's included): they go to SDE's log, and one before the map
// is ready makes SDE show the Classic map instead of a blank one. A file rather than inline, so the page's content
// policy can forbid inline scripts.
window.addEventListener("error", function (e) {
  try {
    window.webkit.messageHandlers.sde.postMessage(JSON.stringify({ type: "jsError", message: String(e.message || "error"), source: e.filename || "", line: e.lineno || 0 }));
  } catch (_) {}
});
