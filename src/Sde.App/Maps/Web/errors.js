// Loaded first, so it hears every script's errors (MapLibre's included): they go to SDE's log, and one before the map
// is ready makes SDE show the Classic map instead of a blank one. A file rather than inline, so the page's content
// policy can forbid inline scripts.
function sdeReportError(message, source, line) {
  try {
    window.webkit.messageHandlers.sde.postMessage(JSON.stringify({ type: "jsError", message: String(message || "error"), source: source || "", line: line || 0 }));
  } catch (_) {}
}
window.addEventListener("error", function (e) {
  sdeReportError(e.message, e.filename, e.lineno);
});
// A failed async load (a promise nobody caught) or something the content policy blocked would otherwise leave the map blank.
window.addEventListener("unhandledrejection", function (e) {
  const r = e.reason;
  sdeReportError("unhandled rejection: " + (r && r.message ? r.message : String(r)), "", 0);
});
window.addEventListener("securitypolicyviolation", function (e) {
  sdeReportError("content policy blocked " + (e.blockedURI || "something") + " (" + e.violatedDirective + ")", e.sourceFile, e.lineNumber);
});
