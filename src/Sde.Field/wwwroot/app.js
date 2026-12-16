// SDE phone form: a small page served by SDE on the Mac. No libraries; everything is built with DOM calls (never
// innerHTML), so text from the database is always shown as text.
(function () {
  "use strict";

  var state = { assessment: null, pairToken: null, run: null };

  function $(id) { return document.getElementById(id); }

  // Over HTTPS (the Mac's opt-in mode) the "not encrypted" notice would be wrong.
  if (location.protocol === "https:") {
    var notice = document.querySelector(".notice");
    if (notice) { notice.parentNode.removeChild(notice); }
  }

  function el(tag, attrs, children) {
    var e = document.createElement(tag);
    if (attrs) {
      Object.keys(attrs).forEach(function (k) {
        if (k === "text") { e.textContent = attrs[k]; }
        else if (k === "className") { e.className = attrs[k]; }
        else if (attrs[k] === true) { e.setAttribute(k, ""); }
        else if (attrs[k] !== false && attrs[k] != null) { e.setAttribute(k, attrs[k]); }
      });
    }
    (children || []).forEach(function (c) { if (c) { e.appendChild(c); } });
    return e;
  }

  function show(section) {
    ["pair", "find", "edit"].forEach(function (s) { $(s).hidden = s !== section; });
    window.scrollTo(0, 0);
  }

  function message(text) {
    var m = $("message");
    m.textContent = text || "";
    m.hidden = !text;
  }

  // Every call: same-origin cookie; changes also carry X-SDE: 1 (the server refuses them without it).
  // timeoutMs (optional) gives up on a request that hangs when the signal goes, so the send queue can try again.
  function api(method, path, body, isForm, timeoutMs) {
    var headers = { "Accept": "application/json" };
    if (method !== "GET") { headers["X-SDE"] = "1"; }
    if (state.run) { headers["X-SDE-Run"] = state.run; }
    if (body && !isForm) { headers["Content-Type"] = "application/json"; }
    var abort = timeoutMs && window.AbortController ? new AbortController() : null;
    var timer = abort ? setTimeout(function () { abort.abort(); }, timeoutMs) : null;
    return fetch(path, {
      method: method,
      headers: headers,
      credentials: "same-origin",
      signal: abort ? abort.signal : undefined,
      body: body ? (isForm ? body : JSON.stringify(body)) : undefined
    }).then(function (res) {
      clearTimeout(timer);
      return res.json().catch(function () { return null; }).then(function (data) {
        // A connection can break after the headers arrive. A partial success reply isn't an acknowledgement.
        if (res.ok && !data) { return { ok: false, status: 0, data: { error: "The reply from the Mac was incomplete." } }; }
        data = data || {};
        if (res.status === 401 && path !== "/api/pair") {
          showPair(null, data.error);
        }
        return { ok: res.ok, status: res.status, data: data };
      });
    }, function () {
      clearTimeout(timer);
      return { ok: false, status: 0, data: { error: "Can't reach the Mac. Check that this phone is on the same Wi-Fi and the phone form is still running." } };
    });
  }

  // ───────── Pairing ─────────

  function showPair(token, text) {
    state.run = null;
    state.assessment = null;
    $("earlier").hidden = true;
    if (token) { state.pairToken = token; }
    $("pin-row").hidden = !!state.pairToken;
    $("pair-help").textContent = state.pairToken
      ? "Type your name, then tap Pair."
      : "Type the 6-digit PIN shown on the Mac (Settings, Phone form), or scan its QR code with the camera.";
    $("who").hidden = true;
    message(text || "");
    show("pair");
  }

  $("pair-form").addEventListener("submit", function (e) {
    e.preventDefault();
    var name = $("pair-name").value.trim();
    if (!name) { message("Type your name first."); $("pair-name").focus(); return; }
    var body = { name: name };
    if (state.pairToken) { body.token = state.pairToken; } else { body.pin = $("pair-pin").value.trim(); }
    api("POST", "/api/pair", body).then(function (r) {
      if (!r.ok) {
        // A used or expired link: fall back to the PIN.
        state.pairToken = null;
        showPair(null, r.data.error || "Pairing didn't work. Try again.");
        return;
      }
      state.pairToken = null;
      $("pair-pin").value = "";
      paired(r.data.name, r.data.run);
    });
  });

  function paired(name, run) {
    state.run = run;
    $("who").textContent = "Paired as " + name;
    $("who").hidden = false;
    message("");
    show("find");
    teams();
    search("");
    flush();   // anything left in the send queue goes now
  }

  // ───────── My assignments ─────────

  var teamKey = "sde-team";

  function savedTeam() {
    try { return localStorage.getItem(teamKey) || ""; } catch (e) { return ""; }
  }

  function teams() {
    api("GET", "/api/teams").then(function (r) {
      if (!r.ok || r.data.length === 0) { $("mine").hidden = true; return; }
      var select = $("team");
      while (select.options.length > 1) { select.remove(1); }
      r.data.forEach(function (t) { select.appendChild(el("option", { value: t.teamId, text: t.name })); });
      var saved = savedTeam();
      select.value = r.data.some(function (t) { return t.teamId === saved; }) ? saved : "";
      $("mine").hidden = false;
      assignments(select.value);
    });
  }

  function assignments(teamId) {
    var list = $("assignments");
    list.textContent = "";
    if (!teamId) { return; }
    api("GET", "/api/teams/" + teamId + "/assignments").then(function (r) {
      if (!r.ok) { message(r.data.error); return; }
      if (r.data.length === 0) {
        list.appendChild(el("li", { text: "Nothing assigned to this team yet." }));
        return;
      }
      r.data.forEach(function (a) {
        var prefix = a.routeOrder ? a.routeOrder + ". " : "";
        var extra = [a.shortCode, a.status !== "Assigned" ? a.status : null, a.dueDate ? "Due " + a.dueDate : null];
        list.appendChild(structureItem(a.structure, prefix, extra));
      });
    });
  }

  $("team").addEventListener("change", function () {
    try { localStorage.setItem(teamKey, $("team").value); } catch (e) { }
    assignments($("team").value);
  });

  // ───────── Search and add ─────────

  function structureItem(s, prefix, extra) {
    var meta = [s.city, s.owner, s.parcel ? "Parcel " + s.parcel : null, s.recordId ? "Record " + s.recordId : null, s.result]
      .concat(extra || []).filter(function (x) { return x; }).join(" · ");
    var b = el("button", { type: "button" }, [
      el("span", { className: "addr", text: (prefix || "") + s.address }),
      el("span", { className: "meta", text: meta || s.structureType })
    ]);
    b.addEventListener("click", function () { openStructure(s); });
    var nav = navigateLink(s);
    return el("li", nav ? { className: "has-nav" } : null, [b, nav]);
  }

  // A link to directions, separate from the button that opens the structure: Apple Maps on an iPhone or iPad,
  // Google Maps elsewhere. The position is used when there is one, otherwise the address text; no link with neither.
  function isApple() {
    var ua = navigator.userAgent || "";
    return /iPhone|iPad|iPod/.test(ua) || (/Macintosh/.test(ua) && navigator.maxTouchPoints > 1);
  }

  function navigateLink(s) {
    var where = null;
    if (typeof s.latitude === "number" && typeof s.longitude === "number") {
      where = s.latitude + "," + s.longitude;
    } else if (s.address && s.address !== "(no address)") {
      where = [s.address, s.city].filter(function (x) { return x; }).join(", ");
    }
    if (!where) { return null; }
    var q = encodeURIComponent(where).replace(/%2C/g, ",");
    var href = isApple() ? "https://maps.apple.com/?daddr=" + q
      : "https://www.google.com/maps/dir/?api=1&destination=" + q;
    return el("a", { className: "navigate", href: href, target: "_blank", rel: "noopener noreferrer",
      "aria-label": "Navigate to " + s.address, text: "Navigate" });
  }

  function search(q) {
    api("GET", "/api/structures?q=" + encodeURIComponent(q)).then(function (r) {
      var list = $("results");
      list.textContent = "";
      if (!r.ok) { message(r.data.error); return; }
      if (r.data.length === 0) {
        list.appendChild(el("li", { text: q ? "Nothing matches. Add the structure below." : "No structures yet." }));
        return;
      }
      r.data.forEach(function (s) { list.appendChild(structureItem(s)); });
    });
  }

  $("search-form").addEventListener("submit", function (e) {
    e.preventDefault();
    search($("search").value.trim());
  });

  $("show-add").addEventListener("click", function () {
    $("add-form").hidden = false;
    $("show-add").hidden = true;
    $("add-number").focus();
  });

  $("cancel-add").addEventListener("click", function () {
    $("add-form").hidden = true;
    $("show-add").hidden = false;
  });

  $("add-form").addEventListener("submit", function (e) {
    e.preventDefault();
    var type = document.querySelector("input[name=type]:checked").value;
    var changes = [];
    Array.prototype.forEach.call($("add-form").querySelectorAll("input[data-key]"), function (i) {
      if (i.value.trim()) { changes.push({ key: i.getAttribute("data-key"), value: i.value.trim() }); }
    });
    api("POST", "/api/structures", { structureType: parseInt(type, 10), changes: changes }).then(function (r) {
      if (!r.ok) { message(r.data.error || "Couldn't add the structure."); return; }
      $("add-form").reset();
      $("add-form").hidden = true;
      $("show-add").hidden = false;
      renderAssessment(r.data, true);
    });
  });

  function openStructure(s) {
    message("");
    var call = s.assessmentId
      ? api("GET", "/api/assessments/" + s.assessmentId)
      : api("POST", "/api/properties/" + s.propertyId + "/assessments");
    call.then(function (r) {
      if (!r.ok) { message(r.data.error || "Couldn't open that structure."); return; }
      renderAssessment(r.data, true);
    });
  }

  function openAssessment(id) {
    message("");
    api("GET", "/api/assessments/" + id).then(function (r) {
      if (!r.ok) { message(r.data.error || "Couldn't open that assessment."); return; }
      renderAssessment(r.data, true);
    });
  }

  $("back").addEventListener("click", function () {
    state.assessment = null;
    show("find");
    assignments($("team").value);
    search($("search").value.trim());
  });

  // ───────── One assessment ─────────

  function fieldId(key) { return "f-" + key.replace(/\./g, "-"); }

  // What the page is built from: when it is the same after a save, only values are refreshed (nothing is rebuilt
  // under the person's finger).
  function keysOf(a) {
    return a.assessmentId + "#" + a.steps.map(function (s) {
      return s.step + ":" + s.fields.map(function (f) { return f.key + ":" + f.options.length; }).join(",");
    }).join("|") + "#E" + a.elements.map(function (e) { return e.id; }).join(",") +
      "#C" + a.costAdjustments.map(function (c) { return c.id; }).join(",");
  }

  function renderAssessment(a, fresh) {
    revision++;
    var previous = state.assessment;
    state.assessment = a;
    $("edit-heading").textContent = a.address;
    var hasPercent = typeof a.percentDamage === "number";
    $("edit-summary").textContent = [a.structureType, a.status, hasPercent ? null : a.result].filter(function (x) { return x; }).join(" · ");
    showResult(a);
    $("locked").hidden = !a.locked;
    $("locked").textContent = a.locked ? a.lockedMessage : "";
    $("photo-count").textContent = a.photoCount === 1 ? "1 photo" : a.photoCount + " photos";
    Array.prototype.forEach.call($("photo-form").elements, function (c) { c.disabled = a.locked; });
    if (fresh) { $("save-status").textContent = waiting > 0 ? waitingText(waiting) : ""; }

    if (!fresh && previous && keysOf(previous) === keysOf(a)) {
      // Same fields: only refresh values the person isn't typing in.
      a.steps.forEach(function (s) { s.fields.forEach(function (f) { setValue(f); }); });
      refreshCosts(a);
      refreshElements(a);
    } else {
      var open = {};
      if (!fresh) {
        Array.prototype.forEach.call($("steps").querySelectorAll("details"), function (d) { open[d.getAttribute("data-step")] = d.open; });
      }
      var steps = $("steps");
      steps.textContent = "";
      a.steps.forEach(function (s, i) {
        var d = el("details", { "data-step": String(s.step) }, [el("summary", { text: s.step + ". " + s.name })]);
        d.open = open[String(s.step)] !== undefined ? open[String(s.step)] : (fresh && i === 0);
        s.fields.forEach(function (f) { d.appendChild(control(f, a.locked)); });
        if (s.step === costStep) { costControls(a).forEach(function (c) { d.appendChild(c); }); }
        if (s.step === damageStep) { elementControls(a).forEach(function (c) { d.appendChild(c); }); }
        steps.appendChild(d);
      });
      refreshCosts(a);
      refreshElements(a);
    }
    refreshIssues(a);
    renderStatus(a);
    renderOthers(a, fresh);
    show("edit");
  }

  // ───────── Rule checks (advisory: they never block a save) ─────────

  function issueNode(i) {
    return el("p", { className: "field-issue " + i.severity }, [
      el("span", { className: "issue-kind", text: i.severity === "error" ? "Fix: " : "Check: " }),
      document.createTextNode(i.message)
    ]);
  }

  // Fills a container with issues, only when they changed, so the page isn't redrawn under the person's finger.
  function fillIssues(box, list) {
    var sig = list.map(function (i) { return i.severity + ":" + i.message; }).join("\n");
    if (box.getAttribute("data-sig") === sig) { return; }
    box.setAttribute("data-sig", sig);
    box.textContent = "";
    list.forEach(function (i) { box.appendChild(issueNode(i)); });
  }

  function refreshIssues(a) {
    var byKey = {}, loose = [];
    (a.issues || []).forEach(function (i) {
      var box = i.key ? $(fieldId(i.key) + "-issues") : null;
      if (box) { (byKey[i.key] = byKey[i.key] || []).push(i); } else { loose.push(i); }
    });
    a.steps.forEach(function (s) {
      s.fields.forEach(function (f) {
        var box = $(fieldId(f.key) + "-issues");
        if (box) { fillIssues(box, byKey[f.key] || []); }
      });
    });
    fillIssues($("issues-list"), loose);
    $("issues-card").hidden = loose.length === 0;
  }

  // ───────── Numbers and money ─────────

  var costStep = 5, damageStep = 6;

  function money(v) {
    if (typeof v !== "number") { return "$0.00"; }
    var s = Math.abs(v).toFixed(2).replace(/\B(?=(\d{3})+(?!\d))/g, ",");
    return (v < 0 ? "-$" : "$") + s;
  }

  function plain(v) { return typeof v === "number" ? String(v) : ""; }

  // Reads a number as typed (commas, a dollar sign and spaces are fine). Empty is null; anything else is NaN.
  function readNumber(text) {
    var t = (text || "").replace(/[,$\s]/g, "");
    if (t === "") { return null; }
    return /^-?(\d+\.?\d*|\.\d+)$/.test(t) ? parseFloat(t) : NaN;
  }

  function setText(id, text) { var e = $(id); if (e) { e.textContent = text; } }

  function setInput(id, value, locked) {
    var input = $(id);
    if (!input) { return; }
    input.disabled = locked;
    if (input !== document.activeElement) { input.value = value; }
  }

  function numberInput(id, label, describedBy) {
    var input = el("input", { id: id, type: "text", inputmode: "decimal", autocomplete: "off", "aria-describedby": describedBy });
    return [el("label", { "for": id, text: label }), input];
  }

  // ───────── Damage by element ─────────

  var quickValues = [0, 25, 50, 75, 100];

  function elementControls(a) {
    var parts = [];
    if (a.damageUndetermined) {
      parts.push(el("p", { className: "hint", text: "Damage is undetermined (Inspection step), so these values don't affect the result." }));
    }
    parts.push(el("p", { className: "hint", text: "0% is untouched, 100% must be fully replaced. Tap a value or type an exact one." }));
    a.elements.forEach(function (e) {
      var base = "el-" + e.id;
      var name = el("p", { className: "element-name", id: base + "-name", text: e.name });
      var share = el("span", { className: "element-share", id: base + "-share" });
      var segments = el("div", { className: "segments", role: "group", "aria-labelledby": base + "-name" });
      quickValues.forEach(function (v) {
        var b = el("button", { type: "button", "data-value": String(v), "aria-pressed": "false", "aria-label": e.name + " " + v + " percent", text: String(v) });
        b.addEventListener("click", function () { saveElement(e.id, v); });
        segments.appendChild(b);
      });
      var input = el("input", { id: base, type: "text", inputmode: "decimal", autocomplete: "off", "aria-describedby": base + "-error" });
      input.addEventListener("change", function () {
        var v = readNumber(input.value);
        if (v === null || isNaN(v) || v < 0 || v > 100) { fieldError(base, e.name + ": type a percentage from 0 to 100."); return; }
        saveElement(e.id, v);
      });
      var title = el("div", { className: "element-title" }, [
        name,
        el("p", { className: "element-meta" }, [share, el("span", { className: "element-dollars", id: base + "-dollars" })])
      ]);
      var entry = el("div", { className: "with-unit" }, [
        el("label", { "for": base, className: "sr-only", text: e.name + ", percent damaged" }),
        input,
        el("span", { className: "suffix", "aria-hidden": "true", text: "%" })
      ]);
      parts.push(el("div", { className: "element", id: base + "-row" }, [
        el("div", { className: "element-head" }, [title, entry]),
        segments,
        el("p", { className: "field-error", id: base + "-error", hidden: true })
      ]));
    });
    parts.push(el("dl", { className: "totals" }, [
      el("dt", { text: "Total damage" }), el("dd", { id: "total-damage" }),
      el("dt", { text: "Replacement cost" }), el("dd", { id: "total-replacement-2" })
    ]));
    return parts;
  }

  function refreshElements(a) {
    a.elements.forEach(function (e) {
      var base = "el-" + e.id;
      setText(base + "-share", typeof e.share === "number" ? e.share.toFixed(1).replace(/\.0$/, "") + "% of cost" : "");
      setText(base + "-dollars", money(e.damageValue) + " damage");
      setInput(base, plain(e.damaged), a.locked);
      var row = $(base + "-row");
      if (!row) { return; }
      Array.prototype.forEach.call(row.querySelectorAll(".segments button"), function (b) {
        b.setAttribute("aria-pressed", Number(b.getAttribute("data-value")) === e.damaged ? "true" : "false");
        b.disabled = a.locked;
      });
    });
    setText("total-damage", money(a.totals.computedDamages));
    setText("total-replacement-2", money(a.totals.replacementCost));
  }

  function saveElement(id, value) {
    send("elements", { elements: [{ id: id, damaged: value }] }, "el-" + id);
  }

  // ───────── Cost adjustments ─────────

  function costControls(a) {
    var parts = [];
    if (a.costAdjustments.length > 0) {
      parts.push(el("h4", { text: "Cost adjustments" }));
      parts.push(el("p", { className: "hint", text: "Features that add to the replacement cost." }));
      a.costAdjustments.forEach(function (c) {
        var base = "ca-" + c.id;
        var title = el("div", { className: "line-head" }, [
          el("p", { className: "line-name", id: base + "-name", text: c.name + (c.units ? " (" + c.units + ")" : "") }),
          el("p", { className: "line-total", id: base + "-total" })
        ]);
        var q = numberInput(base + "-q", "Quantity", base + "-error");
        var u = numberInput(base + "-u", "Unit cost ($)", base + "-error");
        var line = el("div", { className: "line", role: "group", "aria-labelledby": base + "-name" }, [
          title,
          el("div", { className: "pair" }, [el("div", null, q), el("div", null, u)]),
          el("p", { className: "field-error", id: base + "-error", hidden: true })
        ]);
        [q[1], u[1]].forEach(function (i) { i.addEventListener("change", function () { saveCost(c, base); }); });
        parts.push(line);
      });
    }
    parts.push(el("h4", { text: "Additional adjustments" }));
    parts.push(el("p", { className: "hint", text: "Up to 7 lines of your own." }));
    var shown = 0;
    a.additionalAdjustments.forEach(function (x) {
      var base = "aa-" + x.line;
      var used = !!(x.name || typeof x.quantity === "number" || typeof x.unitCost === "number");
      var n = el("label", { "for": base + "-n", text: "Description" });
      var name = el("input", { id: base + "-n", type: "text", autocomplete: "off", maxlength: "255", "aria-describedby": base + "-error" });
      var q = numberInput(base + "-q", "Quantity", base + "-error");
      var u = numberInput(base + "-u", "Unit cost ($)", base + "-error");
      var line = el("div", { className: "line", id: base, role: "group", "aria-labelledby": base + "-title", hidden: !used && shown > 0 ? true : false }, [
        el("div", { className: "line-head" }, [
          el("p", { className: "line-name", id: base + "-title", text: "Line " + x.line }),
          el("p", { className: "line-total", id: base + "-total" })
        ]),
        n, name,
        el("div", { className: "pair" }, [el("div", null, q), el("div", null, u)]),
        el("p", { className: "field-error", id: base + "-error", hidden: true })
      ]);
      if (used || shown === 0) { shown++; }
      [name, q[1], u[1]].forEach(function (i) { i.addEventListener("change", function () { saveAdditional(x.line, base); }); });
      parts.push(line);
    });
    var more = el("button", { type: "button", id: "add-line", className: "secondary", text: "Add a line" });
    more.addEventListener("click", function () {
      var next = $("steps").querySelector(".line[id^='aa-'][hidden]");
      if (next) { next.hidden = false; $(next.id + "-n").focus(); }
      more.hidden = !$("steps").querySelector(".line[id^='aa-'][hidden]");
    });
    parts.push(more);
    parts.push(el("dl", { className: "totals" }, [
      el("dt", { text: "Adjustments" }), el("dd", { id: "total-adjustments" }),
      el("dt", { text: "Replacement cost" }), el("dd", { id: "total-replacement" }),
      el("dt", { text: "Actual cash value" }), el("dd", { id: "total-acv" })
    ]));
    return parts;
  }

  function refreshCosts(a) {
    a.costAdjustments.forEach(function (c) {
      var base = "ca-" + c.id;
      setInput(base + "-q", plain(c.quantity), a.locked);
      setInput(base + "-u", plain(c.unitCost), a.locked);
      setText(base + "-total", money(c.totalCost));
    });
    a.additionalAdjustments.forEach(function (x) {
      var base = "aa-" + x.line;
      setInput(base + "-n", x.name || "", a.locked);
      setInput(base + "-q", plain(x.quantity), a.locked);
      setInput(base + "-u", plain(x.unitCost), a.locked);
      setText(base + "-total", money(x.totalCost));
    });
    var more = $("add-line");
    if (more) { more.hidden = a.locked || !$("steps").querySelector(".line[id^='aa-'][hidden]"); }
    setText("total-adjustments", money(a.totals.totalAdjustments));
    setText("total-replacement", money(a.totals.replacementCost));
    setText("total-acv", money(a.totals.actualCashValue));
  }

  function numbersOf(base, label) {
    var q = readNumber($(base + "-q").value), u = readNumber($(base + "-u").value);
    if (isNaN(q)) { fieldError(base, label + " quantity: type a number."); return null; }
    if (isNaN(u)) { fieldError(base, label + " unit cost: type a number."); return null; }
    return { quantity: q, unitCost: u };
  }

  function saveCost(c, base) {
    var n = numbersOf(base, c.name);
    if (n) { send("costs", { adjustments: [{ id: c.id, quantity: n.quantity, unitCost: n.unitCost }] }, base); }
  }

  function saveAdditional(lineNumber, base) {
    var n = numbersOf(base, "Line " + lineNumber);
    if (n) { send("costs", { additional: [{ line: lineNumber, name: $(base + "-n").value, quantity: n.quantity, unitCost: n.unitCost }] }, base); }
  }

  // ───────── Status ─────────

  function renderStatus(a) {
    var box = $("status-choices");
    var built = Array.prototype.map.call(box.querySelectorAll("button"), function (b) { return b.getAttribute("data-value"); }).join(",");
    var wanted = a.statusChoices.map(function (c) { return c.id; }).join(",");
    if (built !== wanted) {
      box.textContent = "";
      a.statusChoices.forEach(function (c) {
        var b = el("button", { type: "button", "data-value": c.id, "aria-pressed": "false", text: c.name });
        b.addEventListener("click", function () {
          if (b.getAttribute("aria-pressed") === "true") { return; }
          send("status", { status: c.id }, null);
        });
        box.appendChild(b);
      });
    }
    Array.prototype.forEach.call(box.querySelectorAll("button"), function (b) {
      b.setAttribute("aria-pressed", b.getAttribute("data-value") === a.statusValue ? "true" : "false");
    });
    box.hidden = a.statusChoices.length === 0;
    $("status-note").textContent = a.statusNote || "";
    $("status-card").hidden = a.locked;
  }

  // ───────── The structure's other assessments ─────────

  function renderOthers(a, fresh) {
    var list = $("others-list");
    list.textContent = "";
    if (a.assessments.length > 1) {
      a.assessments.forEach(function (o) {
        var b = el("button", { type: "button", "aria-current": o.current ? "true" : null }, [
          el("span", { className: "addr", text: o.label }),
          el("span", { className: "meta", text: o.status + (o.current ? " · Open now" : "") })
        ]);
        b.addEventListener("click", function () { if (!o.current) { openAssessment(o.assessmentId); } });
        list.appendChild(el("li", null, [b]));
      });
    }
    if (fresh) {
      $("another-confirm").hidden = true;
      $("another").hidden = false;
    }
  }

  $("another").addEventListener("click", function () {
    $("another").hidden = true;
    $("another-confirm").hidden = false;
    $("another-yes").focus();
  });

  $("another-no").addEventListener("click", function () {
    $("another-confirm").hidden = true;
    $("another").hidden = false;
    $("another").focus();
  });

  $("another-yes").addEventListener("click", function () {
    var a = state.assessment;
    $("another-yes").disabled = true;
    api("POST", "/api/properties/" + a.propertyId + "/assessments", { another: true }).then(function (r) {
      $("another-yes").disabled = false;
      if (!r.ok) { message(r.data.error || "Couldn't start another assessment."); return; }
      renderAssessment(r.data, true);
      $("save-status").textContent = "Started a new assessment on the Mac.";
    });
  });

  // ───────── The result and its staff gauge ─────────

  var svgNs = "http://www.w3.org/2000/svg";
  var line = 50;   // FEMA's substantial damage line, in percent

  function svg(tag, attrs, text) {
    var e = document.createElementNS(svgNs, tag);
    Object.keys(attrs || {}).forEach(function (k) { e.setAttribute(k, attrs[k]); });
    if (text) { e.textContent = text; }
    return e;
  }

  function percentText(p) { return p.toFixed(1) + "%"; }

  // Water blue below the line, amber within 10 points of it, red at or above it.
  function toneOf(p) { return p >= line ? "substantial" : p >= line - 10 ? "close" : "not-substantial"; }

  function showResult(a) {
    var box = $("result");
    if (typeof a.percentDamage !== "number") { box.hidden = true; return; }
    var p = a.percentDamage;
    var message = (a.damageMessage || "").trim();
    box.className = "result " + toneOf(p);
    $("result-value").textContent = percentText(p);
    $("result-text").textContent = message;
    $("result-text").hidden = !message;

    var fill = Math.max(0, Math.min(100, p));
    var drawing = svg("svg", { "aria-hidden": "true", focusable: "false" });
    drawing.appendChild(svg("rect", { "class": "track", x: "0", y: "8", width: "100%", height: "14", rx: "3" }));
    if (fill > 0) { drawing.appendChild(svg("rect", { "class": "water", x: "0", y: "8", width: fill + "%", height: "14", rx: "3" })); }
    for (var i = 0; i <= 100; i += 10) {
      drawing.appendChild(svg("line", { "class": "tick", x1: i + "%", x2: i + "%", y1: "22", y2: i % 50 === 0 ? "31" : "27" }));
    }
    // The high-water mark: a red line at 50 percent that stands above and below the track.
    drawing.appendChild(svg("line", { "class": "halo", x1: line + "%", x2: line + "%", y1: "1", y2: "29" }));
    drawing.appendChild(svg("line", { "class": "mark", x1: line + "%", x2: line + "%", y1: "1", y2: "29" }));
    drawing.appendChild(svg("text", { x: "0", y: "45", "text-anchor": "middle" }, "0"));
    drawing.appendChild(svg("text", { "class": "line", x: line + "%", y: "45", "text-anchor": "middle" }, line + "%"));
    drawing.appendChild(svg("text", { x: "100%", y: "45", "text-anchor": "middle" }, "100%"));

    var gauge = $("gauge");
    gauge.setAttribute("aria-label", "Gauge: " + percentText(p) + " damaged, " + (p >= line ? "at or above" : "below") +
      " the " + line + "% substantial damage line.");
    gauge.textContent = "";
    gauge.appendChild(drawing);
    box.hidden = false;
  }

  function control(f, locked) {
    var id = fieldId(f.key);
    var wrap = el("div", { className: "field" });
    var input;
    if (f.kind === "yesno") {
      input = el("input", { type: "checkbox", id: id });
      input.checked = f.value === "True";
      wrap.appendChild(el("label", { className: "check", "for": id }, [input, document.createTextNode(f.label)]));
    } else {
      var label = el("label", { "for": id, text: f.label });
      if (f.unit) { label.appendChild(el("span", { className: "unit", text: " (" + f.unit + ")" })); }
      wrap.appendChild(label);
      if (f.options.length > 0 || f.kind === "lookup" || f.kind === "state" || f.kind === "county" || f.kind === "structureType") {
        input = el("select", { id: id });
        if (f.kind !== "structureType") { input.appendChild(el("option", { value: "", text: "(none)" })); }
        f.options.forEach(function (o) { input.appendChild(el("option", { value: o.id, text: o.name })); });
      } else if (f.kind === "multiline") {
        input = el("textarea", { id: id, rows: "4" });
      } else if (f.kind === "date") {
        input = el("input", { id: id, type: "date" });
      } else if (f.kind === "number") {
        input = el("input", { id: id, type: "text", inputmode: "decimal", autocomplete: "off" });
      } else {
        input = el("input", { id: id, type: "text", autocomplete: "off" });
      }
      wrap.appendChild(input);
    }
    input.setAttribute("data-key", f.key);
    input.disabled = locked;
    var error = el("p", { className: "field-error", id: id + "-error", hidden: true });
    var issues = el("div", { className: "field-issues", id: id + "-issues" });
    input.setAttribute("aria-describedby", error.id + " " + issues.id);
    wrap.appendChild(error);
    wrap.appendChild(issues);
    input.addEventListener("change", function () { save(f.key, readValue(input)); });
    setValue(f, input);
    return wrap;
  }

  function readValue(input) {
    if (input.type === "checkbox") { return input.checked ? "True" : "False"; }
    return input.value;
  }

  function setValue(f, input) {
    input = input || $(fieldId(f.key));
    if (!input || input === document.activeElement) { return; }
    var v = f.value == null ? "" : f.value;
    if (input.type === "checkbox") { input.checked = v === "True"; }
    else if (input.type === "date") { input.value = v.substring(0, 10); }
    else { input.value = v; }
    input.disabled = state.assessment.locked;
  }

  // Shows (or clears) the error under a control; idBase is the control's id.
  function fieldError(idBase, text) {
    var e = $(idBase + "-error");
    if (!e) { message(text); return; }
    e.textContent = text || "";
    e.hidden = !text;
  }

  function save(key, value) {
    send("changes", { changes: [{ key: key, value: value }] }, fieldId(key));
  }

  // ───────── The send queue ─────────
  // Every save against an existing assessment is queued first (IndexedDB, or memory when the browser has none), then sent
  // one at a time in the order made. A dropped signal or temporary server error leaves it queued for retry.
  // A refusal (such as an invalid value) drops it and shows the error. IndexedDB is scoped to this address and port.
  // The Mac reuses the port when it can, so a queue can outlive the phone form run it was made in.
  // Each entry carries the run id the Mac gave at pairing, and
  // entries from another run wait until the inspector says whether to send or discard them.

  var memoryQueue = [];
  var dbPromise = null;
  var queueWrites = Promise.resolve();
  var seqCounter = 0;
  var waiting = 0;
  var pumping = false, again = false, retryTimer = null;
  var answeringEarlier = false, received = null;
  var revision = 0;
  $("edit").addEventListener("input", function () { revision++; });

  function nextSeq() { seqCounter = (seqCounter + 1) % 1000; return Date.now() * 1000 + seqCounter; }

  function openDb() {
    if (!dbPromise) {
      dbPromise = new Promise(function (resolve) {
        try {
          var open = window.indexedDB.open("sde-phone", 1);
          open.onupgradeneeded = function () { open.result.createObjectStore("queue", { keyPath: "seq" }); };
          open.onsuccess = function () { resolve(open.result); };
          open.onerror = open.onblocked = function () { resolve(null); };
        } catch (e) { resolve(null); }
      });
    }
    return dbPromise;
  }

  // Runs fn(store) in one transaction; resolves with the request's result, or null when there is no database.
  function inStore(mode, fn) {
    return openDb().then(function (db) {
      if (!db) { return null; }
      return new Promise(function (resolve, reject) {
        var t = db.transaction("queue", mode);
        var req;
        try { req = fn(t.objectStore("queue")); }
        catch (e) { t.abort(); reject(e); return; }
        t.oncomplete = function () { resolve(req && req.result); };
        t.onerror = t.onabort = function () { reject(t.error); };
      });
    });
  }

  function bySeq(a, b) { return a.seq - b.seq; }

  function queueAll() {
    return queueWrites.then(function () {
      return inStore("readonly", function (s) { return s.getAll(); });
    }).then(function (rows) {
      return (rows || []).concat(memoryQueue).sort(bySeq);
    });
  }

  function queueAdd(entry) {
    revision++;
    queueWrites = queueWrites.then(function () {
      return inStore("readwrite", function (s) { return s.put(entry); });
    }).then(function (r) {
      if (r === null) { memoryQueue.push(entry); }
    }, function () { memoryQueue.push(entry); });
    return queueWrites;
  }

  function queueRemove(seq) {
    if (memoryQueue.some(function (e) { return e.seq === seq; })) {
      memoryQueue = memoryQueue.filter(function (e) { return e.seq !== seq; });
      return Promise.resolve();
    }
    return inStore("readwrite", function (s) { return s.delete(seq); });
  }

  function waitingText(n) {
    return n === 1
      ? "1 change waiting for the Mac. It sends when this phone reconnects."
      : n + " changes waiting for the Mac. They send when this phone reconnects.";
  }

  function newId() {
    var c = window.crypto;
    if (c && c.randomUUID) { try { return c.randomUUID(); } catch (e) { } }   // needs a secure context; this page is plain HTTP
    var b = new Uint8Array(16), hex = "";
    if (c && c.getRandomValues) { c.getRandomValues(b); } else { for (var i = 0; i < 16; i++) { b[i] = Math.floor(Math.random() * 256); } }
    for (var j = 0; j < 16; j++) { hex += (b[j] < 16 ? "0" : "") + b[j].toString(16); }
    return hex;
  }

  // Queues a save and starts sending. errorId is where a refusal is shown (null: the page's message).
  function send(what, body, errorId) {
    var id = state.assessment.assessmentId;
    $("save-status").textContent = "Saving…";
    queueAdd({ seq: nextSeq(), run: state.run, assessmentId: id, what: what, body: body, errorId: errorId }).then(flush);
  }

  function request(e) {
    var path = "/api/assessments/" + e.assessmentId + "/" + e.what;
    if (e.what !== "photos") { return api("POST", path, e.body, false, 30000); }
    var data = new FormData();
    data.append("photo", e.blob, e.fileName);
    data.append("description", e.description || "");
    data.append("uploadId", e.uploadId);
    if (e.markup) { data.append("markup", e.markup); }
    return api("POST", path, data, true, 180000);
  }

  // Sends what is queued, oldest first, stopping at the first thing that can't be sent yet.
  function flush() {
    if (answeringEarlier) { return; }
    if (pumping) { again = true; return; }
    pumping = true;
    clearTimeout(retryTimer);
    step().catch(function () {
      again = false;
      queueError();
      retryLater();
    }).then(function () {
      pumping = false;
      if (again) { again = false; flush(); }
    });
  }

  function retryLater() {
    clearTimeout(retryTimer);
    retryTimer = setTimeout(flush, 15000);
  }

  function step() {
    // A delete may have succeeded even though the next read failed. Finish reconciling that reply
    // before looking for another item, even when the queue is now empty.
    if (received) { return finishDelivery(); }
    return queueAll().then(function (list) {
      waiting = list.length;
      if (answeringEarlier || list.length === 0 || !state.run) { return; }   // paired() starts the queue
      var e = list[0];
      if (e.run !== state.run) { askAboutEarlier(list); return; }
      return request(e).then(function (r) {
        if (r.status === 401) { return; }   // paired() resumes the queue once this phone pairs again
        if (r.status === 0 || r.status === 408 || r.status === 429 || r.status >= 500) {
          // Even if this read fails, we know at least the current change is still waiting.
          return queueAll().then(function (pending) { waiting = pending.length; }, function () { }).then(function () {
            if (state.assessment) { $("save-status").textContent = waitingText(waiting); }
            retryLater();
          });
        }
        received = { entry: e, response: r, removed: false };
        return finishDelivery();
      });
    });
  }

  function finishDelivery() {
    var ack = received;
    var removed = ack.removed ? Promise.resolve() : queueRemove(ack.entry.seq);
    return removed.then(function () {
      ack.removed = true;
      return refreshAfterDelivery(ack.entry, ack.response);
    });
  }

  function refreshAfterDelivery(e, r) {
    var writes = queueWrites;
    return queueAll().then(function (list) {
      // An edit made while the database was being read may still be waiting to enter the queue.
      if (writes !== queueWrites) { return refreshAfterDelivery(e, r); }
      waiting = list.length;
      // A queued photo only updates the count. It cannot replace the calculated values in this reply.
      var moreEdits = list.some(function (o) { return o.assessmentId === e.assessmentId && o.what !== "photos"; });
      if (e.run === state.run) { delivered(e, r, waiting, moreEdits); }
      received = null;
      if (waiting > 0) { return step(); }
    });
  }

  function delivered(e, r, remaining, more) {
    var here = state.assessment && state.assessment.assessmentId === e.assessmentId;
    var status = remaining > 0 ? "Saving…" : "";
    if (r.ok) {
      if (here) {
        showError(e.errorId, "");
        if (e.what === "photos") {
          revision++;
          state.assessment.photoCount = r.data.photoCount;
          $("photo-count").textContent = r.data.photoCount === 1 ? "1 photo" : r.data.photoCount + " photos";
        } else if (!more) {
          renderAssessment(r.data, false);   // later saves are still on their way, so their values aren't overwritten yet
        }
      }
      if (remaining === 0) { status = e.what === "photos" ? "Photo added on the Mac." : "Saved on the Mac."; }
    } else {
      var text = r.data.error || (e.what === "photos" ? "The photo wasn't added." : "Not saved.");
      if (here) { showError(e.what === "photos" ? null : e.errorId, text); } else { message(text); }
      if (r.status === 409 && here && !more) { reload(e.assessmentId); }
    }
    if (state.assessment) { $("save-status").textContent = status; }
  }

  // Changes made before the phone form was last started on the Mac. The Mac may have newer edits by now, so the inspector
  // chooses: send them (each replaces the Mac's value for that field) or discard them.
  function earlierOf(list) { return list.filter(function (o) { return o.run !== state.run; }); }

  function askAboutEarlier(list) {
    var n = earlierOf(list).length;
    $("earlier-text").textContent = (n === 1
      ? "1 change made before the phone form was last started on the Mac is still on this phone. Send it to the Mac, or discard it?"
      : n + " changes made before the phone form was last started on the Mac are still on this phone. Send them to the Mac, or discard them?") +
      " A change that is sent replaces the Mac's value for that field, even one edited on the Mac since.";
    if (state.assessment) { $("save-status").textContent = waitingText(list.length); }
    $("earlier").hidden = false;
  }

  function answerEarlier(keep) {
    if (answeringEarlier) { return; }
    answeringEarlier = true;
    $("earlier").hidden = true;
    queueAll().then(function (list) {
      var earlier = earlierOf(list);
      var stored = earlier.filter(function (e) { return memoryQueue.indexOf(e) < 0; });
      var run = state.run;
      var updated = stored.length === 0 ? Promise.resolve() : inStore("readwrite", function (s) {
        stored.forEach(function (e) {
          if (keep) { s.put(Object.assign({}, e, { run: run })); }
          else { s.delete(e.seq); }
        });
      });
      return updated.then(function () {
        if (keep) {
          earlier.forEach(function (e) { if (memoryQueue.indexOf(e) >= 0) { e.run = run; } });
        } else {
          memoryQueue = memoryQueue.filter(function (e) { return earlier.indexOf(e) < 0; });
        }
        return queueAll();
      });
    }).then(function (list) {
      answeringEarlier = false;
      waiting = list.length;
      if (!keep && waiting === 0 && state.assessment) { $("save-status").textContent = ""; }
      flush();
    }, function () {
      answeringEarlier = false;
      $("earlier").hidden = false;
      queueError();
    });
  }

  function queueError() {
    var text = "This phone couldn't update its saved changes. Try again.";
    if (state.assessment) { $("save-status").textContent = text; }
    else { message(text); }
  }

  $("earlier-send").addEventListener("click", function () { answerEarlier(true); });
  $("earlier-discard").addEventListener("click", function () { answerEarlier(false); });

  window.addEventListener("online", flush);
  document.addEventListener("visibilitychange", function () { if (document.visibilityState === "visible") { flush(); } });

  function showError(errorId, text) {
    if (errorId) { fieldError(errorId, text); } else { message(text); }
  }

  function reload(id) {
    var requested = revision;
    api("GET", "/api/assessments/" + id).then(function (r) {
      if (r.ok && requested === revision && state.assessment && state.assessment.assessmentId === id) {
        renderAssessment(r.data, false);
      }
    });
  }

  // ───────── Photos ─────────

  var maxEdge = 2560, bigFile = 3 * 1024 * 1024;

  function readBytes(blob) {
    return new Promise(function (resolve, reject) {
      var reader = new FileReader();
      reader.onload = function () { resolve(new Uint8Array(reader.result)); };
      reader.onerror = function () { reject(reader.error); };
      reader.readAsArrayBuffer(blob);
    });
  }

  // The JPEG's APP1 Exif segment (marker, length and all), or null. Its date taken and GPS position are what the Mac checks.
  function findExif(bytes) {
    var p = 2;
    while (p + 4 <= bytes.length && bytes[p] === 0xFF) {
      var marker = bytes[p + 1];
      if (marker === 0xDA || marker === 0xD9) { return null; }
      var len = bytes[p + 2] * 256 + bytes[p + 3];
      if (len < 2 || p + 2 + len > bytes.length) { return null; }
      if (marker === 0xE1 && len >= 8 && bytes[p + 4] === 0x45 && bytes[p + 5] === 0x78 && bytes[p + 6] === 0x69 &&
          bytes[p + 7] === 0x66 && bytes[p + 8] === 0 && bytes[p + 9] === 0) {
        return bytes.slice(p, p + 2 + len);
      }
      p += 2 + len;
    }
    return null;
  }

  // Sets IFD0's Orientation (0x0112) to 1 in a copy of the segment: the new pixels are already upright. Throws when the
  // segment isn't laid out as expected, so the caller sends the original photo.
  function uprightExif(seg) {
    var tiff = 10;   // marker 2 + length 2 + "Exif\0\0" 6
    var view = new DataView(seg.buffer, seg.byteOffset, seg.byteLength);
    var order = String.fromCharCode(seg[tiff], seg[tiff + 1]);
    if (order !== "II" && order !== "MM") { throw new Error("byte order"); }
    var little = order === "II";
    if (view.getUint16(tiff + 2, little) !== 42) { throw new Error("tiff"); }
    var ifd = tiff + view.getUint32(tiff + 4, little);
    var count = view.getUint16(ifd, little);
    for (var i = 0; i < count; i++) {
      var entry = ifd + 2 + i * 12;
      if (entry + 12 > seg.length) { throw new Error("ifd"); }
      if (view.getUint16(entry, little) === 0x0112) {
        view.setUint16(entry + 8, 1, little);
        return seg;
      }
    }
    return seg;   // no Orientation tag: nothing to turn
  }

  function decode(file) {
    // "from-image" so the pixels come out upright; a browser that doesn't know it throws, and the original is sent.
    return window.createImageBitmap(file, { imageOrientation: "from-image" });
  }

  // Resolves with a smaller JPEG (Exif kept) or the original file when it is small enough, isn't a JPEG, or anything fails.
  function shrink(file) {
    if (file.type !== "image/jpeg" || !window.createImageBitmap) { return Promise.resolve(file); }
    var original = null, exif = null, bitmap = null;
    return readBytes(file).then(function (bytes) {
      if (bytes[0] !== 0xFF || bytes[1] !== 0xD8) { throw new Error("not a JPEG"); }
      original = bytes;
      var seg = findExif(bytes);
      exif = seg ? uprightExif(seg) : null;
      return decode(file);
    }).then(function (b) {
      bitmap = b;
      var longEdge = Math.max(b.width, b.height);
      if (longEdge <= maxEdge && file.size <= bigFile) { throw new Error("small enough"); }
      var scale = Math.min(1, maxEdge / longEdge);
      var canvas = document.createElement("canvas");
      canvas.width = Math.max(1, Math.round(b.width * scale));
      canvas.height = Math.max(1, Math.round(b.height * scale));
      canvas.getContext("2d").drawImage(b, 0, 0, canvas.width, canvas.height);
      return new Promise(function (resolve, reject) {
        canvas.toBlob(function (blob) { if (blob) { resolve(blob); } else { reject(new Error("encode")); } }, "image/jpeg", 0.85);
      });
    }).then(function (blob) {
      if (!exif) { return blob.size < file.size ? blob : file; }
      return readBytes(blob).then(function (made) {
        if (made[0] !== 0xFF || made[1] !== 0xD8) { throw new Error("encode"); }
        var out = new Blob([made.subarray(0, 2), exif, made.subarray(2)], { type: "image/jpeg" });
        return out.size < file.size ? out : file;
      });
    }).then(function (out) {
      if (bitmap.close) { bitmap.close(); }
      return out;
    }, function () {
      if (bitmap && bitmap.close) { bitmap.close(); }
      return file;
    });
  }

  // ───────── Water line on a photo ─────────
  // The person drags a line across the photo (or uses the two sliders). Its ends are fractions of the photo's width and
  // height, measured on the same photo the upload sends (shrunk and upright), in the Mac's PhotoMarkup format.

  var waterColor = "#1565C0", labelMax = 200, minLine = 0.01;
  var mark = { prepared: null, line: null, ready: false };
  var markEls = {};
  var drag = null;

  function round4(v) { return Math.round(Math.min(1, Math.max(0, v)) * 10000) / 10000; }

  function buildMarkStep() {
    var box = markEls.box = el("div", { className: "mark-box", role: "group", "aria-label": "Photo to mark", "aria-describedby": "mark-help" });
    // A canvas, not an <img>: the photo is drawn from its own pixels, so no URL made from it reaches the page.
    markEls.img = el("canvas", { className: "mark-photo", role: "img", "aria-label": "The photo you chose" });
    markEls.overlay = svg("svg", { "class": "mark-overlay", viewBox: "0 0 1 1", preserveAspectRatio: "none", "aria-hidden": "true" });
    markEls.halo = svg("line", { "class": "mark-halo", "vector-effect": "non-scaling-stroke" });
    markEls.line = svg("line", { "class": "mark-line", "vector-effect": "non-scaling-stroke" });
    markEls.overlay.appendChild(markEls.halo);
    markEls.overlay.appendChild(markEls.line);
    markEls.dots = [el("span", { className: "mark-dot" }), el("span", { className: "mark-dot" })];
    box.appendChild(markEls.img);
    box.appendChild(markEls.overlay);
    markEls.dots.forEach(function (d) { box.appendChild(d); });

    markEls.left = el("input", { id: "mark-left", type: "range", min: "0", max: "100", step: "1", value: "50" });
    markEls.right = el("input", { id: "mark-right", type: "range", min: "0", max: "100", step: "1", value: "50" });
    markEls.label = el("input", { id: "mark-label", type: "text", maxlength: String(labelMax), placeholder: "Water line 3 ft 2 in", autocomplete: "off" });
    markEls.clear = el("button", { type: "button", className: "secondary", text: "Clear the line" });
    markEls.controls = el("div", { className: "mark-controls" }, [
      el("label", { "for": "mark-left", text: "Left end of the line: how far down the photo" }), markEls.left,
      el("label", { "for": "mark-right", text: "Right end of the line: how far down the photo" }), markEls.right,
      el("label", { "for": "mark-label", text: "Label (optional)" }), markEls.label,
      el("p", { className: "hint", text: "For example: Water line 3 ft 2 in." }),
      markEls.clear
    ]);
    markEls.note = el("p", { className: "hint", hidden: true });
    markEls.body = el("div", { hidden: true }, [
      el("p", { id: "mark-help", className: "hint", text: "Optional. Drag across the photo where the water reached. Drag again to redo it. Or use the two sliders below to place the line without dragging." }),
      box, markEls.controls
    ]);
    $("mark-step").appendChild(el("h4", { text: "Mark the water line" }));
    $("mark-step").appendChild(markEls.note);
    $("mark-step").appendChild(markEls.body);

    box.addEventListener("pointerdown", onDown);
    box.addEventListener("pointermove", onMove);
    box.addEventListener("pointerup", onUp);
    box.addEventListener("pointercancel", onCancel);
    markEls.left.addEventListener("input", fromSliders);
    markEls.right.addEventListener("input", fromSliders);
    markEls.clear.addEventListener("click", function () { mark.line = null; drawLine(); });
  }

  function markShown() { mark.ready = true; markEls.note.hidden = true; markEls.body.hidden = false; }

  function markFailed() {
    mark.ready = false;
    markEls.body.hidden = true;
    markEls.note.hidden = false;
    markEls.note.textContent = "This browser can't show that photo, so the water line can't be drawn here. You can draw it on the Mac after the photo is added.";
  }

  // Draws the upright photo, no larger than the upload size (a phone limits how big a canvas can be).
  function drawMarkPhoto(bitmap) {
    var scale = Math.min(1, maxEdge / Math.max(bitmap.width, bitmap.height));
    var c = markEls.img;
    c.width = Math.max(1, Math.round(bitmap.width * scale));
    c.height = Math.max(1, Math.round(bitmap.height * scale));
    c.getContext("2d").drawImage(bitmap, 0, 0, c.width, c.height);
    if (bitmap.close) { bitmap.close(); }
  }

  function drawLine() {
    var l = mark.line;
    ["halo", "line"].forEach(function (k) {
      if (l) {
        markEls[k].setAttribute("x1", l.x1); markEls[k].setAttribute("y1", l.y1);
        markEls[k].setAttribute("x2", l.x2); markEls[k].setAttribute("y2", l.y2);
      }
      markEls[k].style.display = l ? "" : "none";
    });
    markEls.dots.forEach(function (d, i) {
      d.style.display = l ? "" : "none";
      if (l) { d.style.left = (100 * (i ? l.x2 : l.x1)) + "%"; d.style.top = (100 * (i ? l.y2 : l.y1)) + "%"; }
    });
    var a = l ? Math.round(l.y1 * 100) : 50, b = l ? Math.round(l.y2 * 100) : 50;
    markEls.left.value = a; markEls.right.value = b;
    markEls.left.setAttribute("aria-valuetext", l ? a + " percent down from the top" : "No line yet");
    markEls.right.setAttribute("aria-valuetext", l ? b + " percent down from the top" : "No line yet");
    markEls.clear.disabled = !l;
  }

  // The sliders set how far down the line's left and right ends are; with no line yet, it starts level across the photo.
  function fromSliders() {
    var l = mark.line || { x1: 0.02, x2: 0.98, y1: 0, y2: 0 };
    l.y1 = markEls.left.value / 100;
    l.y2 = markEls.right.value / 100;
    mark.line = l;
    drawLine();
  }

  function pointIn(e) {
    var r = markEls.img.getBoundingClientRect();
    return { x: Math.min(1, Math.max(0, (e.clientX - r.left) / r.width)), y: Math.min(1, Math.max(0, (e.clientY - r.top) / r.height)) };
  }

  function onDown(e) {
    if (!mark.ready || (e.button != null && e.button > 0)) { return; }
    e.preventDefault();
    try { markEls.box.setPointerCapture(e.pointerId); } catch (x) { }
    var p = pointIn(e);
    drag = { id: e.pointerId, before: mark.line };
    mark.line = { x1: p.x, y1: p.y, x2: p.x, y2: p.y };
    drawLine();
  }

  function onMove(e) {
    if (!drag || e.pointerId !== drag.id) { return; }
    var p = pointIn(e);
    mark.line.x2 = p.x; mark.line.y2 = p.y;
    drawLine();
  }

  function onUp(e) {
    if (!drag || e.pointerId !== drag.id) { return; }
    onMove(e);
    var l = mark.line, dx = l.x2 - l.x1, dy = l.y2 - l.y1;
    if (Math.sqrt(dx * dx + dy * dy) < minLine) { mark.line = drag.before; }   // a tap, not a line
    else if (l.x2 < l.x1) { mark.line = { x1: l.x2, y1: l.y2, x2: l.x1, y2: l.y1 }; }   // left end first
    drag = null;
    drawLine();
  }

  function onCancel(e) {
    if (!drag || e.pointerId !== drag.id) { return; }
    mark.line = drag.before;
    drag = null;
    drawLine();
  }

  function resetMark() {
    mark.prepared = null; mark.line = null; mark.ready = false; drag = null;
    markEls.label.value = "";
    markEls.body.hidden = true;
    markEls.note.hidden = true;
    markEls.img.width = 0; markEls.img.height = 0;
    $("mark-step").hidden = true;
    drawLine();
  }

  // After a photo is chosen: prepare the file the upload will send and show that one, so the marks fit its pixels.
  function startMark(file) {
    resetMark();
    if (!file || !window.createImageBitmap) { return; }
    $("mark-step").hidden = false;
    var prepared = mark.prepared = { file: file, promise: shrink(file) };
    prepared.promise.then(decode).then(function (bitmap) {
      if (mark.prepared !== prepared) { if (bitmap.close) { bitmap.close(); } return; }
      drawMarkPhoto(bitmap);
      markShown();
    }, function () {
      if (mark.prepared === prepared) { markFailed(); }
    });
  }

  function markupJson() {
    var l = mark.line;
    if (!l || !mark.ready) { return null; }
    var words = markEls.label.value.trim();
    return JSON.stringify({ Version: 1, Shapes: [{
      Kind: "WaterLine", X1: round4(l.x1), Y1: round4(l.y1), X2: round4(l.x2), Y2: round4(l.y2),
      Text: words ? words.slice(0, labelMax) : null, Color: waterColor, Width: 0.006
    }] });
  }

  buildMarkStep();
  drawLine();
  $("photo").addEventListener("change", function () { startMark($("photo").files && $("photo").files[0]); });
  $("photo-form").addEventListener("reset", resetMark);

  $("photo-form").addEventListener("submit", function (e) {
    e.preventDefault();
    var input = $("photo");
    if (!input.files || input.files.length === 0) { message("Take or choose a photo first."); return; }
    var file = input.files[0];
    if (file.size > 25 * 1024 * 1024) { message("That photo is larger than 25 MB."); return; }
    var id = state.assessment.assessmentId;
    var run = state.run;
    var description = $("photo-description").value;
    var markup = markupJson();
    var button = $("photo-form").querySelector("button[type=submit]");
    button.disabled = true;
    $("save-status").textContent = "Preparing photo…";
    var ready = mark.prepared && mark.prepared.file === file ? mark.prepared.promise : shrink(file);
    ready.then(function (blob) {
      var name = file.name || "photo.jpg";
      return queueAdd({ seq: nextSeq(), run: run, assessmentId: id, what: "photos", blob: blob, fileName: name, description: description, uploadId: newId(), markup: markup });
    }).then(function () {
      button.disabled = false;
      message("");
      $("photo-form").reset();
      $("save-status").textContent = "Uploading photo…";
      flush();
    });
  });

  // ───────── Start ─────────

  var token = new URLSearchParams(window.location.search).get("t");
  if (token) {
    // Keep the one-time token out of the history and address bar.
    window.history.replaceState(null, "", "/");
  }
  api("GET", "/api/session").then(function (r) {
    if (r.ok) { paired(r.data.name, r.data.run); } else { showPair(token, token ? "" : null); }
  });
})();
