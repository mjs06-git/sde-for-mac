(() => {
  "use strict";

  // Edit mode on the map. This only draws what the app sends in state.edit and reports gestures (a click, a drag, a
  // key); the app changes the layer, snaps new positions and sends the result back. Lines and areas are drawn with the
  // sketch in map.js, which the app also snaps when the shape is finished.
  const SOURCE = "sde-edit";

  window.sdeEditor = ({ map, post, getState }) => {
    let edit = null;
    let snap = null; // [lon, lat] of the ring that shows where a new position would snap to
    let probePending = false;
    let styleKey = "";

    const active = () => getState().mode === "Edit" && !!edit && !!edit.layerKey;
    const feature = (geometry, properties) => ({ type: "Feature", geometry, properties });

    const colors = () => {
      const s = getState();
      return { accent: s.accent || "#1769c2", card: s.theme === "dark" ? "#1e2430" : "#ffffff" };
    };

    const render = () => {
      const src = map.getSource(SOURCE);
      if (!src) return;
      const features = [];
      if (active() && snap) features.push(feature({ type: "Point", coordinates: snap }, { k: "snap" }));
      src.setData({ type: "FeatureCollection", features });
    };

    const paint = () => {
      const { accent } = colors();
      map.setPaintProperty("sde-edit-snap", "circle-stroke-color", accent);
    };

    const ensureLayers = () => {
      if (map.getSource(SOURCE)) return;
      map.addSource(SOURCE, { type: "geojson", data: { type: "FeatureCollection", features: [] } });
      const { accent } = colors();
      map.addLayer({
        id: "sde-edit-snap",
        type: "circle",
        source: SOURCE,
        filter: ["==", ["get", "k"], "snap"],
        paint: { "circle-radius": 9, "circle-color": "transparent", "circle-stroke-width": 2.5, "circle-stroke-color": accent },
      });
    };

    const sync = () => {
      edit = getState().edit || null;
      if (!active()) snap = null;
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
      probePending = true;
      setTimeout(() => { probePending = false; }, 120);
      post({ type: "editProbe", lat: lngLat.lat, lon: lngLat.lng });
    };

    const hover = (e) => {
      const s = getState();
      if (active() && (s.sketch !== "None" || edit.tool === "AddPoint")) probe(e.lngLat);
    };

    const click = (e) => {
      if (!active()) return false;
      if (edit.tool === "AddPoint") {
        post({ type: "editPoint", lat: e.lngLat.lat, lon: e.lngLat.lng });
        return true;
      }
      return edit.tool !== "Change";
    };

    const showSnap = (lat, lon) => {
      probePending = false;
      snap = lat == null ? null : [lon, lat];
      render();
    };

    return { ensureLayers, sync, hover, click, showSnap };
  };
})();
