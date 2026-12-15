(() => {
  "use strict";

  // Edit mode on the map. This only draws what the app sends in state.edit and reports gestures (a click, a drag, a
  // key); the app changes the layer, snaps new positions and sends the result back. Lines and areas are drawn with the
  // sketch in map.js, which the app also snaps when the shape is finished.
  //
  // state.edit.shape is the picked shape: its corners ({part, ring, index, lat, lon}, a ring without its closing
  // corner) and the middle of each edge ({part, ring, index of the edge's first corner, lat, lon}).
  const SOURCE = "sde-edit";
  const HIT = 9; // pixels: how close a press has to be to a corner or a middle dot
  const REACH = 8; // pixels: how close to the shape's outline a press picks it up
  const MOVED = 4; // pixels a press must travel to be a drag

  window.sdeEditor = ({ map, post, getState, suppressClick, wrapLon }) => {
    let edit = null;
    let selected = null; // the picked corner {part, ring, index}, for Delete
    let current = null; // session, layer, tool, revision and picked feature
    let selectionInvalidated = false;
    let drag = null;
    let preview = null; // the shape as the drag would leave it (paths, see pathsOf)
    let snap = null; // [lon, lat] of the ring that shows where a new position would snap to
    let probePending = null;
    let nextProbe = 0;
    let styleKey = "";

    const active = () => getState().mode === "Edit" && !!edit && !!edit.layerKey;
    const shapeOf = () => (active() && edit.tool === "Change" ? edit.shape : null);
    const feature = (geometry, properties) => ({ type: "Feature", geometry, properties });
    const same = (a, b) => !!a && !!b && a.part === b.part && a.ring === b.ring && a.index === b.index;

    const colors = () => {
      const s = getState();
      return { accent: s.accent || "#1769c2", card: s.theme === "dark" ? "#1e2430" : "#ffffff" };
    };

    // The corners grouped into one path per part and ring, each in order (index is the position in pts).
    const pathsOf = (shape) => {
      const paths = new Map();
      for (const v of shape.vertices) {
        const k = `${v.part}/${v.ring}`;
        if (!paths.has(k)) paths.set(k, { part: v.part, ring: v.ring, pts: [] });
        paths.get(k).pts[v.index] = [v.lon, v.lat];
      }
      return [...paths.values()];
    };

    const shapeFeatures = (kind, paths) => {
      if (kind === "Point") return paths.map((p) => feature({ type: "Point", coordinates: p.pts[0] }, { k: "shape" }));
      if (kind === "Line") return paths.filter((p) => p.pts.length >= 2).map((p) => feature({ type: "LineString", coordinates: p.pts }, { k: "shape" }));
      const parts = new Map();
      for (const p of paths) {
        if (!parts.has(p.part)) parts.set(p.part, []);
        parts.get(p.part)[p.ring] = [...p.pts, p.pts[0]];
      }
      return [...parts.values()]
        .filter((rings) => rings[0] && rings[0].length >= 4)
        .flatMap((rings) => {
          const coordinates = rings.filter(Boolean);
          // Stroke only the original closed paths, including holes. Tile clipping may close the fill.
          return [
            feature({ type: "Polygon", coordinates }, { k: "shape" }),
            feature({ type: "MultiLineString", coordinates }, { k: "shape" }),
          ];
        });
    };

    const identity = () => {
      const e = getState().edit;
      return e && JSON.stringify([e.session, e.layerKey, e.tool, e.revision, e.shape?.id]);
    };

    const selectedCorner = () => {
      const shape = shapeOf();
      return shape && current === identity() && shape.vertices.some((v) => same(v, selected)) ? selected : null;
    };

    const render = () => {
      const src = map.getSource(SOURCE);
      if (!src) return;
      const features = [];
      const shape = shapeOf();
      if (shape) {
        const paths = preview || pathsOf(shape);
        features.push(...shapeFeatures(shape.kind, paths));
        if (shape.kind !== "Point") {
          if (!preview) for (const m of shape.mids) features.push(feature({ type: "Point", coordinates: [m.lon, m.lat] }, { k: "mid" }));
          const picked = selectedCorner();
          for (const p of paths) {
            p.pts.forEach((pt, i) => {
              const dragged = drag && drag.kind !== "shape" && drag.moved && same(drag.ref, { part: p.part, ring: p.ring, index: i });
              features.push(feature({ type: "Point", coordinates: pt }, { k: "v", sel: dragged || same(picked, { part: p.part, ring: p.ring, index: i }) }));
            });
          }
        }
      }
      if (active() && snap) features.push(feature({ type: "Point", coordinates: snap }, { k: "snap" }));
      src.setData({ type: "FeatureCollection", features });
    };

    const ensureLayers = () => {
      if (map.getSource(SOURCE)) return;
      map.addSource(SOURCE, { type: "geojson", data: { type: "FeatureCollection", features: [] } });
      const { accent, card } = colors();
      const kind = (k) => ["==", ["get", "k"], k];
      const geometry = (g) => ["==", ["geometry-type"], g];
      map.addLayer({ id: "sde-edit-fill", type: "fill", source: SOURCE, filter: ["all", kind("shape"), geometry("Polygon")], paint: { "fill-color": accent, "fill-opacity": 0.16 } });
      map.addLayer({ id: "sde-edit-line", type: "line", source: SOURCE, filter: ["all", kind("shape"), geometry("LineString")], paint: { "line-color": accent, "line-width": 2.5 } });
      map.addLayer({ id: "sde-edit-point", type: "circle", source: SOURCE, filter: ["all", kind("shape"), geometry("Point")], paint: { "circle-radius": 10, "circle-color": "transparent", "circle-stroke-width": 2.5, "circle-stroke-color": accent } });
      map.addLayer({ id: "sde-edit-mid", type: "circle", source: SOURCE, filter: kind("mid"), paint: { "circle-radius": 3.5, "circle-color": accent, "circle-opacity": 0.7, "circle-stroke-width": 1.5, "circle-stroke-color": card } });
      map.addLayer({
        id: "sde-edit-corner",
        type: "circle",
        source: SOURCE,
        filter: kind("v"),
        paint: {
          "circle-radius": ["case", ["get", "sel"], 6, 4.5],
          "circle-color": ["case", ["get", "sel"], accent, card],
          "circle-stroke-width": 2,
          "circle-stroke-color": ["case", ["get", "sel"], card, accent],
        },
      });
      map.addLayer({ id: "sde-edit-snap", type: "circle", source: SOURCE, filter: kind("snap"), paint: { "circle-radius": 9, "circle-color": "transparent", "circle-stroke-width": 2.5, "circle-stroke-color": accent } });
    };

    const paint = () => {
      const { accent, card } = colors();
      map.setPaintProperty("sde-edit-fill", "fill-color", accent);
      map.setPaintProperty("sde-edit-line", "line-color", accent);
      map.setPaintProperty("sde-edit-point", "circle-stroke-color", accent);
      map.setPaintProperty("sde-edit-mid", "circle-color", accent);
      map.setPaintProperty("sde-edit-mid", "circle-stroke-color", card);
      map.setPaintProperty("sde-edit-corner", "circle-color", ["case", ["get", "sel"], accent, card]);
      map.setPaintProperty("sde-edit-corner", "circle-stroke-color", ["case", ["get", "sel"], card, accent]);
      map.setPaintProperty("sde-edit-snap", "circle-stroke-color", accent);
    };

    const clearSnap = () => {
      snap = null;
      probePending = null;
    };

    const cancel = () => {
      if (drag) map.dragPan.enable();
      drag = null;
      preview = null;
      clearSnap();
    };

    const sync = () => {
      edit = getState().edit || null;
      const next = identity();
      if (current !== next || !active()) {
        // Delete after a reindex must not fall through from an old corner to the whole shape.
        selectionInvalidated = !!selected || !!drag;
        selected = null;
        cancel();
        current = next;
      }
      if (!edit?.snap) clearSnap();
      if (!drag) preview = null;
      const key = `${getState().accent}|${getState().theme}`;
      if (key !== styleKey && map.getLayer("sde-edit-snap")) {
        styleKey = key;
        paint();
      }
      render();
    };

    // The app is asked where a position would snap to, at most one question at a time (it answers with showSnap).
    const probe = (lngLat) => {
      if (!active() || !edit.snap || probePending) return;
      const request = ++nextProbe;
      probePending = request;
      setTimeout(() => { if (probePending === request) probePending = null; }, 120);
      post({ type: "editProbe", lat: lngLat.lat, lon: wrapLon(lngLat.lng), probe: request });
    };

    const showSnap = (lat, lon, request) => {
      if (request !== probePending || !active() || !edit.snap) return;
      probePending = null;
      snap = lat == null ? null : [lon, lat];
      render();
    };

    // ───────────── Finding corners, middle dots and the shape under a press (pixels) ─────────────

    const worldTurn = (lon, reference) => 360 * Math.round((reference - lon) / 360);
    const nearest = (items, pt) => {
      let best = null;
      let bestD = HIT;
      const reference = map.unproject([pt.x, pt.y]).lng;
      for (const it of items) {
        const p = map.project([it.lon + worldTurn(it.lon, reference), it.lat]);
        const d = Math.hypot(p.x - pt.x, p.y - pt.y);
        if (d <= bestD) {
          best = it;
          bestD = d;
        }
      }
      return best;
    };

    const segmentDistance = (p, a, b) => {
      const dx = b.x - a.x;
      const dy = b.y - a.y;
      const t = dx === 0 && dy === 0 ? 0 : Math.max(0, Math.min(1, ((p.x - a.x) * dx + (p.y - a.y) * dy) / (dx * dx + dy * dy)));
      return Math.hypot(p.x - (a.x + t * dx), p.y - (a.y + t * dy));
    };

    // A ring and its holes must all be projected onto the same copy.
    const projectedPaths = (shape, reference) => {
      const turns = new Map();
      return pathsOf(shape).map((p) => {
        if (!turns.has(p.part)) {
          // A long stored edge can put its other endpoint more than half a world from the first.
          let west = Infinity, east = -Infinity;
          for (const [lon] of p.pts) {
            west = Math.min(west, lon);
            east = Math.max(east, lon);
          }
          turns.set(p.part, worldTurn((west + east) / 2, reference));
        }
        const turn = turns.get(p.part);
        return { ...p, pts: p.pts.map(([lon, lat]) => map.project([lon + turn, lat])) };
      });
    };

    const onShape = (shape, pt) => {
      const paths = projectedPaths(shape, map.unproject([pt.x, pt.y]).lng).map((p) => p.pts);
      if (shape.kind === "Point") return paths.some((p) => Math.hypot(p[0].x - pt.x, p[0].y - pt.y) <= REACH + 2);
      const closed = shape.kind === "Polygon";
      let inside = false;
      for (const pts of paths) {
        for (let i = 0; i < pts.length; i++) {
          const a = pts[i];
          const b = pts[(i + 1) % pts.length];
          if (!closed && i === pts.length - 1) break;
          if (segmentDistance(pt, a, b) <= REACH) return true;
          if (closed && (a.y > pt.y) !== (b.y > pt.y) && pt.x < ((b.x - a.x) * (pt.y - a.y)) / (b.y - a.y) + a.x) inside = !inside;
        }
      }
      return inside;
    };

    // ───────────── Gestures ─────────────

    const begin = (d, ev) => {
      selectionInvalidated = false;
      drag = Object.assign({ moved: false, at: null, target: current }, d);
      map.dragPan.disable();
      ev.preventDefault();
      return true;
    };

    // A press in the page's map: true when it started a drag of a corner, a middle dot or the shape.
    const mousedown = (ev, pt) => {
      const shape = shapeOf();
      if (ev.button !== 0 || !shape || current !== identity()) return false;
      const corner = nearest(shape.vertices, pt);
      if (corner) {
        const ref = { part: corner.part, ring: corner.ring, index: corner.index };
        if (ev.altKey) {
          // Option-click takes a corner away.
          post({ type: "editDeleteVertex", ...ref });
          suppressClick();
          ev.preventDefault();
          return true;
        }
        return begin({ kind: "corner", ref, start: pt }, ev);
      }
      const mid = shape.kind === "Point" ? null : nearest(shape.mids, pt);
      if (mid) return begin({ kind: "new", ref: { part: mid.part, ring: mid.ring, index: mid.index }, mid, start: pt }, ev);
      if (onShape(shape, pt)) return begin({ kind: "shape", start: pt }, ev);
      return false;
    };

    const previewOf = (d, pt) => {
      const shape = shapeOf();
      if (!shape) return null;
      const paths = pathsOf(shape).map((p) => ({ ...p, pts: p.pts.slice() }));
      const path = paths.find((p) => p.part === d.ref?.part && p.ring === d.ref?.ring);
      if (d.kind !== "shape" && !path?.pts[d.ref.index]) return null;
      const at = map.unproject([pt.x, pt.y]);
      d.at = [at.lng, at.lat];
      if (d.kind === "corner") {
        const reference = path.pts[d.ref.index][0];
        path.pts[d.ref.index] = [at.lng + worldTurn(at.lng, reference), at.lat];
      } else if (d.kind === "new") {
        path.pts.splice(d.ref.index + 1, 0, [at.lng + worldTurn(at.lng, d.mid.lon), at.lat]);
      } else {
        const dx = pt.x - d.start.x;
        const dy = pt.y - d.start.y;
        const from = map.unproject([d.start.x, d.start.y]).lng;
        const end = map.unproject([pt.x, pt.y]).lng;
        const turn = worldTurn(end, wrapLon(end));
        return projectedPaths(shape, from).map((p) => ({
          ...p,
          pts: p.pts.map((q) => {
            const ll = map.unproject([q.x + dx, q.y + dy]);
            return [ll.lng + turn, ll.lat];
          }),
        }));
      }
      return paths;
    };

    const mousemove = (pt) => {
      if (!drag) return false;
      if (!shapeOf() || drag.target !== identity()) {
        cancel();
        render();
        return false;
      }
      if (!drag.moved && Math.hypot(pt.x - drag.start.x, pt.y - drag.start.y) < MOVED) return true;
      drag.moved = true;
      preview = previewOf(drag, pt);
      if (!preview) {
        cancel();
        render();
        return false;
      }
      render();
      if (drag.kind !== "shape") probe({ lat: drag.at[1], lng: drag.at[0] });
      return true;
    };

    const mouseup = (pt) => {
      if (!drag) return false;
      if (!shapeOf() || drag.target !== identity()) {
        cancel();
        render();
        return false;
      }
      const d = drag;
      drag = null;
      map.dragPan.enable();
      // A moved shape stays drawn where it was dropped until the app's answer arrives (sync), so it doesn't jump back.
      if (d.moved) {
        setTimeout(() => { if (!drag) { preview = null; render(); } }, 400);
      } else {
        preview = null;
      }
      const pick = (ref) => { selected = ref; };
      if (!d.moved) {
        // A corner pressed and let go is picked (for Delete); a middle dot clicked adds a corner there. A press on the
        // shape itself is a click, which picks the shape under it.
        if (d.kind === "corner") {
          pick(d.ref);
          suppressClick();
        } else if (d.kind === "new") {
          pick({ part: d.ref.part, ring: d.ref.ring, index: d.ref.index + 1 });
          post({ type: "editInsertVertex", ...d.ref, lat: d.mid.lat, lon: wrapLon(d.mid.lon) });
          suppressClick();
        }
      } else {
        const to = { lat: d.at ? d.at[1] : 0, lon: d.at ? wrapLon(d.at[0]) : 0 };
        suppressClick();
        if (d.kind === "corner") {
          pick(d.ref);
          post({ type: "editMoveVertex", ...d.ref, ...to });
        } else if (d.kind === "new") {
          pick({ part: d.ref.part, ring: d.ref.ring, index: d.ref.index + 1 });
          post({ type: "editInsertVertex", ...d.ref, ...to });
        } else {
          const from = map.unproject([d.start.x, d.start.y]);
          const end = map.unproject([pt.x, pt.y]);
          // Both ends shift by the same whole turns, so the move is the distance dragged.
          const wrapTurn = wrapLon(from.lng) - from.lng;
          post({ type: "editMoveShape", fromLat: from.lat, fromLon: from.lng + wrapTurn, toLat: end.lat, toLon: end.lng + wrapTurn });
        }
      }
      clearSnap();
      render();
      return true;
    };

    const hover = (e) => {
      const s = getState();
      if (active() && (s.sketch !== "None" || edit.tool === "AddPoint")) probe(e.lngLat);
    };

    // A click picks the shape under it (or none), or with Add points adds a point; true when the page handled it.
    const click = (e) => {
      if (!active()) return false;
      selectionInvalidated = false;
      if (edit.tool === "AddPoint") {
        post({ type: "editPoint", lat: e.lngLat.lat, lon: wrapLon(e.lngLat.lng) });
        return true;
      }
      if (edit.tool !== "Change") return true;
      const ids = ["pts", "line", "fill"].map((s) => `fl-${edit.layerKey}-${s}`).filter((id) => map.getLayer(id));
      const box = [[e.point.x - 10, e.point.y - 10], [e.point.x + 10, e.point.y + 10]];
      const hits = ids.length ? map.queryRenderedFeatures(box, { layers: ids }) : [];
      post({ type: "editPick", id: hits.length ? hits[0].properties._id : null });
      return true;
    };

    // Delete takes away the picked corner, else the shape; Escape lets go of the shape. True when the key was used.
    const key = (e) => {
      if (!shapeOf() || /^(INPUT|SELECT|TEXTAREA)$/.test(e.target?.tagName || "")) return false;
      if (e.key === "Backspace" || e.key === "Delete") {
        e.preventDefault();
        if (e.repeat || current !== identity() || selectionInvalidated) return true;   // holding the key would take the corner, then the whole shape
        const v = selectedCorner();
        if (v) {
          selected = null;
          post({ type: "editDeleteVertex", part: v.part, ring: v.ring, index: v.index });
        } else {
          post({ type: "editDeleteShape" });
        }
        return true;
      }
      if (e.key === "Escape") {
        selected = null;
        post({ type: "editPick", id: null });
        return true;
      }
      return false;
    };

    return { ensureLayers, sync, hover, click, key, mousedown, mousemove, mouseup, showSnap, dragging: () => !!drag };
  };
})();
