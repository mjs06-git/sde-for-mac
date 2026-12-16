import assert from "node:assert/strict";
import test from "node:test";
import { setImmediate as settle } from "node:timers/promises";
import { assessment, key, openForm } from "./phone-form-harness.mjs";

test("the result gauge draws all three labels and the photo overlay still uses SVG", async () => {
  const { find } = await openForm();
  const drawing = find("gauge").children[0];
  assert.deepEqual(drawing.querySelectorAll("text").map(label => label.textContent), ["0", "50%", "100%"]);
  const overlay = find("mark-step").children[2].children[1].querySelectorAll("svg")[0];
  assert.deepEqual(overlay.querySelectorAll("line").map(line => line.getAttribute("class")), ["mark-halo", "mark-line"]);
});

for (const useDatabase of [true, false]) {
  test(`an in-flight save leaves a newer field edit in place (${useDatabase ? "IndexedDB" : "memory"})`, async () => {
    const { find, requests } = await openForm([], useDatabase);
    const input = find("f-Property-City");
    input.value = "First edit";
    input.dispatch("change");
    await settle();
    assert.equal(requests.length, 1);
    input.value = "Second edit";
    input.dispatch("change");
    requests[0].reply(assessment("First edit"));
    await settle();

    assert.equal(input.value, "Second edit");
    assert.equal(find("save-status").textContent, "Saving…");
    assert.equal(requests.length, 2);
    assert.equal(requests[1].body.changes[0].value, "Second edit");
    requests[1].reply(assessment("Second edit"));
    await settle();
    assert.equal(find("save-status").textContent, "Saved on the Mac.");
  });
}

const earlier = [1, 2].map(seq => ({
  seq, run: "previous", assessmentId: "example", what: "changes", body: { changes: [{ key, value: "Old edit" }] },
}));

test("discarding an earlier run clears the open assessment's waiting message", async () => {
  const { db, find, form, requests } = await openForm(earlier);
  form.flush();
  await settle();
  assert.match(find("save-status").textContent, /^2 changes waiting/);
  find("earlier-discard").dispatch("click");
  await settle();
  assert.equal(find("save-status").textContent, "");
  assert.equal(find("earlier").hidden, true);
  assert.equal(db.rows.size, 0);
  assert.equal(requests.length, 0);
});

test("a failed earlier-run update reports the error and retains every entry for retry", async () => {
  const { db, find, form, requests } = await openForm(earlier);
  db.failOn = (op, seq) => op === "put" && seq === 2;
  form.flush();
  await settle();
  find("earlier-send").dispatch("click");
  await settle();
  assert.match(find("save-status").textContent, /couldn't update/);
  assert.equal(find("earlier").hidden, false);
  assert.deepEqual([...db.rows.values()].map(row => row.run), ["previous", "previous"]);
  assert.equal(requests.length, 0);

  db.failOn = null;
  find("earlier-send").dispatch("click");
  await settle();
  assert.equal(requests.length, 1);
  requests[0].reply(assessment("Old edit"));
  await settle();
  assert.equal(requests.length, 2);
  requests[1].reply(assessment("Old edit"));
  await settle();
  assert.equal(db.rows.size, 0);
  assert.equal(find("save-status").textContent, "Saved on the Mac.");
});

test("a failed acknowledgement stops the queue and retries the delete without resending", async () => {
  const { db, find, form, requests } = await openForm();
  const input = find("f-Property-City");
  db.failOn = op => op === "delete";
  input.value = "New edit";
  input.dispatch("change");
  await settle();
  requests[0].reply(assessment("New edit"));
  await settle();
  assert.match(find("save-status").textContent, /couldn't update/);
  assert.equal(db.rows.size, 1);
  assert.equal(requests.length, 1);

  db.failOn = null;
  form.flush();
  await settle();
  assert.equal(requests.length, 1);
  assert.equal(db.rows.size, 0);
  assert.equal(find("save-status").textContent, "Saved on the Mac.");
});

function edit(find) {
  const input = find("f-Property-City");
  input.value = "New edit";
  input.dispatch("change");
}

for (const status of [0, 408, 429, 500, 502, 503, 504]) {
  test(`temporary failure ${status} keeps the exact entry and a timer even when the next read aborts`, async () => {
    const { db, find, requests, timers, retry } = await openForm();
    edit(find);
    await settle();
    const original = structuredClone(db.rows);
    db.failOn = op => op === "getAll";
    requests[0].reply({}, status);
    await settle();
    assert.match(find("save-status").textContent, /^1 change waiting/);
    assert.deepEqual(db.rows, original);
    retry();
    await settle();
    assert.equal(requests.length, 1);
    assert.deepEqual(db.rows, original);
    db.failOn = null;
    retry();
    await settle();
    assert.deepEqual(requests[1].body, requests[0].body);
    requests[1].reply(assessment("New edit"));
    await settle();
    assert.equal(db.rows.size, 0);
    assert.equal(timers.size, 0);
    assert.equal(find("save-status").textContent, "Saved on the Mac.");
  });
}

test("a read abort after deleting an acknowledgement retries reconciliation without resending", async () => {
  const { db, find, requests, timers, retry } = await openForm();
  edit(find);
  await settle();
  db.failOn = op => op === "getAll";
  requests[0].reply({ ...assessment("New edit"), percentDamage: 72 });
  await settle();
  assert.equal(db.rows.size, 0);
  assert.match(find("save-status").textContent, /couldn't update/);
  db.failOn = null;
  retry();
  await settle();
  assert.equal(requests.length, 1);
  assert.equal(find("result-value").textContent, "72.0%");
  assert.equal(find("save-status").textContent, "Saved on the Mac.");
  assert.equal(timers.size, 0);
});

for (const during of [false, true]) {
  test(`a photo queued ${during ? "during" : "before"} the field request leaves the new result visible`, async () => {
    const { db, find, form, requests } = await openForm();
    edit(find);
    if (during) { await settle(); }
    await form.queueAdd({ seq: Number.MAX_SAFE_INTEGER, run: "current", what: "photos", assessmentId: "example",
      blob: new Blob(["sample"]), fileName: "photo.jpg", uploadId: "photo-123" });
    await settle();
    requests[0].reply({ ...assessment("New edit"), percentDamage: 72 });
    await settle();
    assert.equal(requests[1].body.get("uploadId"), "photo-123");
    requests[1].reply({ photoCount: 1 });
    await settle();
    assert.equal(db.rows.size, 0);
    assert.equal(find("result-value").textContent, "72.0%");
    assert.equal(find("photo-count").textContent, "1 photo");
  });
}

for (const action of ["stay", "navigate", "reopen", "type", "edit"]) {
  test(`a conflict refresh respects later input and navigation (${action})`, async () => {
    const { find, form, requests } = await openForm();
    edit(find);
    await settle();
    requests[0].reply({ error: "Locked" }, 409);
    await settle();
    assert.equal(requests[1].options.method, "GET");
    if (action === "navigate" || action === "reopen") {
      form.renderAssessment({ ...assessment("B"), assessmentId: "other" }, true);
      if (action === "reopen") { form.renderAssessment(assessment("Fresh"), true); }
    }
    if (action === "type") { find("edit").dispatch("input"); }
    if (action === "edit") { edit(find); }
    requests[1].reply({ ...assessment("Stale"), percentDamage: 72 });
    await settle();
    assert.equal(form.state.assessment.assessmentId, action === "navigate" ? "other" : "example");
    assert.equal(find("result-value").textContent, action === "stay" ? "72.0%" : "40.0%");
  });
}
