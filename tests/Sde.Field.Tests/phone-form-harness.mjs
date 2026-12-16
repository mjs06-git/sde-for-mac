import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { setImmediate as settle } from "node:timers/promises";
import { runInNewContext } from "node:vm";

const source = readFileSync(new URL("../../src/Sde.Field/wwwroot/app.js", import.meta.url), "utf8");
const html = readFileSync(new URL("../../src/Sde.Field/wwwroot/index.html", import.meta.url), "utf8");
export const key = "Property.City";

export function assessment(value) {
  return {
    assessmentId: "example", address: "Sample Road", percentDamage: 40, photoCount: 0, totals: {},
    steps: [{ step: 1, name: "Structure", fields: [{ key, kind: "text", label: "City", options: [], value }] }],
    elements: [], costAdjustments: [], additionalAdjustments: [], statusChoices: [], assessments: [],
  };
}

// Transactions stage their changes, then either complete or fail without writing any of them.
function queueDatabase(rows) {
  const database = {
    rows: new Map(rows.map(row => [row.seq, row])),
    failOn: null,
    open() {
      const request = { result: this };
      queueMicrotask(() => request.onsuccess());
      return request;
    },
    transaction(store, mode) {
      assert.equal(store, "queue");
      const tx = {};
      const operations = [];
      function request(op, seq, apply) {
        const result = {};
        operations.push({ op, seq, apply, result });
        return result;
      }
      tx.objectStore = () => ({
        getAll: () => request("getAll", null, pending => structuredClone([...pending.values()])),
        put: row => request("put", row.seq, pending => { pending.set(row.seq, structuredClone(row)); return row.seq; }),
        delete: seq => request("delete", seq, pending => { pending.delete(seq); }),
      });
      queueMicrotask(() => {
        const pending = new Map(database.rows);
        for (const { op, seq, apply, result } of operations) {
          if (database.failOn?.(op, seq)) { tx.onabort(); return; }
          result.result = apply(pending);
        }
        if (mode === "readwrite") { database.rows = pending; }
        tx.oncomplete();
      });
      return tx;
    },
  };
  return database;
}

export async function openForm(rows = [], useDatabase = true) {
  const elements = new Map();
  class Element {
    constructor(tag) {
      this.tag = tag;
      this.attributes = {};
      this.children = [];
      this.style = {};
      this.listeners = new Map();
      this.elements = [];
    }
    setAttribute(key, value) {
      this.attributes[key] = value;
      if (key === "id") { this.id = value; elements.set(value, this); }
    }
    getAttribute(key) { return this.attributes[key]; }
    set textContent(value) { this.text = value; this.children = []; }
    get textContent() { return this.text ?? ""; }
    appendChild(child) { this.children.push(child); }
    addEventListener(type, fn) { this.listeners.set(type, fn); }
    dispatch(type) { this.listeners.get(type)(); }
    querySelectorAll(tag) { return this.children.filter(child => child.tag === tag); }
  }
  for (const [, id] of html.matchAll(/\bid="([^"]+)"/g)) { elements.set(id, new Element()); }
  const find = id => elements.get(id) ?? null;
  const document = {
    activeElement: null, getElementById: find, addEventListener() {},
    createElement: tag => new Element(tag), createElementNS: (_, tag) => new Element(tag),
  };
  const db = useDatabase ? queueDatabase(rows) : undefined;
  const requests = [];
  const location = { protocol: "http:", search: "" };
  const window = { indexedDB: db, location, scrollTo() {}, addEventListener() {} };
  const timers = new Map();
  const context = {
    document, window, location, URLSearchParams, FormData,
    clearTimeout(timer) { timers.delete(timer); },
    setTimeout(fn, ms) { const timer = {}; timers.set(timer, { fn, ms }); return timer; },
    fetch(path, options) {
      if (path === "/api/session") { return Promise.resolve({ ok: false, status: 401, json: async () => ({}) }); }
      return new Promise(resolve => requests.push({
        path, options,
        body: typeof options.body === "string" ? JSON.parse(options.body) : options.body,
        reply: (data, status = 200) => resolve({ ok: status === 200, status, json: async () => data }),
      }));
    },
  };
  // Enter the edit view directly while running the production rendering, input handlers and queue.
  runInNewContext(source.replace(/\}\)\(\);\s*$/, "globalThis.form = { state, renderAssessment, flush, queueAdd };\n})();"), context);
  await settle();
  const form = context.form;
  form.state.run = "current";
  form.renderAssessment(assessment("Starting value"), true);
  function retry() {
    assert.equal(timers.size, 1);
    const [timer, { fn, ms }] = [...timers][0];
    assert.equal(ms, 15000);
    timers.delete(timer);
    fn();
  }
  return { db, find, form, requests, timers, retry };
}
