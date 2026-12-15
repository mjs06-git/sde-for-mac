// Drive one pass through the page's real queue against PhoneFormService. The next pass starts
// with exactly the rows left in the simulated browser database, as after reloading the page.
import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { setImmediate as settle } from "node:timers/promises";
import { openForm } from "../Sde.Field.Tests/phone-form-harness.mjs";

const { address, token, id, rows, action } = JSON.parse(readFileSync(0, "utf8"));
const paired = await fetch(new URL("/api/pair", address), {
  method: "POST", headers: { "X-SDE": "1", "Content-Type": "application/json" },
  body: JSON.stringify({ token, name: "Test Inspector" }),
});
assert.equal(paired.status, 200);
const cookie = paired.headers.get("set-cookie").split(";")[0];
const { run } = await paired.json();
const { form, db, requests, find } = await openForm(rows ?? []);
form.state.assessment.assessmentId = id;
form.state.run = run;
if (action === "queue") {
  const input = find("f-Property-City");
  input.value = "Elsewhere";
  input.dispatch("change");
} else {
  form.flush();
}
await settle();
if (action === "send" || action === "discard") {
  assert.equal(requests.length, 0);
  assert.equal(find("earlier").hidden, false);
  assert.deepEqual([...db.rows.values()], rows);
  // Another tab with the previous run id cannot send through the freshly paired cookie.
  const stale = await fetch(new URL("/api/assessments/" + id + "/changes", address), {
    method: "POST", headers: { cookie, "X-SDE": "1", "X-SDE-Run": rows[0].run, "Content-Type": "application/json" },
    body: JSON.stringify(rows[0].body),
  });
  assert.equal(stale.status, 401);
  find("earlier-" + action).dispatch("click");
  await settle();
}
assert.equal(requests.length, action === "discard" ? 0 : 1);
if (requests.length) {
  const { path, options, reply } = requests[0];
  assert.equal(options.headers["X-SDE-Run"], run);
  const before = structuredClone(db.rows);
  options.headers.cookie = cookie;
  const response = await fetch(new URL(path, address), options);
  assert.equal(response.status, action === "queue" ? 503 : 200);
  form.state.assessment = null; // The inspector has returned to Find.
  reply(await response.json(), response.status);
  await settle();
  if (action === "queue") { assert.deepEqual(db.rows, before); }
}
assert.equal(db.rows.size, action === "queue" ? 1 : 0);
console.log(JSON.stringify([...db.rows.values()]));
