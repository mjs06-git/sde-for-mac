const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');
const path = require('node:path');

const source = fs.readFileSync(path.join(__dirname, '../../../src/Sde.App/Maps/Web/map.js'), 'utf8');

function setup(center = 370, offset = 360) {
  let postEdit, map;
  const handlers = {}, mapHandlers = {}, messages = [], timers = [];
  const mapElement = { addEventListener: (name, fn) => { handlers['map:' + name] = fn; }, getBoundingClientRect: () => ({ left: 0, top: 0, width: 100, height: 100 }) };
  const elements = { map: mapElement, 'box-select': { style: {} }, 'reset-north': {} };
  const window = {
    location: { href: 'http://localhost/' }, matchMedia: () => ({ matches: false }),
    addEventListener: (name, fn) => { handlers[name] = fn; },
    webkit: { messageHandlers: { sde: { postMessage: msg => messages.push(JSON.parse(msg)) } } },
    sdeEditor: ({ post }) => { postEdit = post; return { mousedown: () => false, dragging: () => false, ensureLayers() {}, sync() {} }; },
  };
  class MapMock {
    constructor() { map = this; this.dragPan = { enable() {}, disable() {} }; }
    on(name, fn) { (mapHandlers[name] ||= []).push(fn); }
    getCenter() { return { lng: center, lat: 10 }; }
    getBounds() { return { getWest: () => center - 20, getEast: () => center + 20, getSouth: () => 0, getNorth: () => 20 }; }
    getBearing() { return 0; }
    getZoom() { return 4; }
    getLayer() { return false; }
    project([lon, lat]) { return { x: lon - offset, y: lat }; }
    unproject([x, y]) { return { lng: x + offset, lat: y }; }
  }
  class LngLat { constructor(lng) { this.lng = lng; } wrap() { return { lng: ((this.lng + 180) % 360 + 360) % 360 - 180 }; } }
  const maplibregl = { Map: MapMock, LngLat, Popup: class {} };
  vm.runInNewContext(source, { window, document: { getElementById: id => elements[id], documentElement: { dataset: {}, style: { setProperty() {} } } }, maplibregl, URL, setTimeout: fn => { timers.push(fn); return timers.length; }, clearTimeout() {}, performance: { now: () => 0 } });
  return { window, handlers, mapHandlers, messages, timers, postEdit, map };
}

test('reports center and bounds in the same wrapped world', () => {
  const { mapHandlers, messages, timers } = setup();
  mapHandlers.moveend[0]();
  timers[0]();
  const view = messages.find(m => m.type === 'viewChanged');
  assert.equal(view.centerLon, 10);
  assert.equal(view.minLon, -10);
  assert.equal(view.maxLon, 30);
});

test('a tile overlay outside its scale range stays hidden after the tiles are tried again', async () => {
  const { window, mapHandlers, map } = setup();
  const layers = new Map(), sources = new Map();
  Object.assign(map, {
    getLayer: id => layers.get(id), addLayer: l => layers.set(l.id, { visibility: 'visible' }), removeLayer: id => layers.delete(id), moveLayer() {},
    getSource: id => sources.get(id), addSource: (id, s) => sources.set(id, { ...s, setData() {} }), removeSource: id => sources.delete(id),
    setLayoutProperty: (id, _, v) => { if (layers.has(id)) layers.get(id).visibility = v; }, setPaintProperty() {}, setFilter() {},
    getStyle: () => ({ layers: [] }), addImage() {}, hasImage: () => true, resize() {}, queryRenderedFeatures: () => [], triggerRepaint() {}, jumpTo() {},
  });
  for (const fn of mapHandlers.load) await fn();
  window.sdeMap.applyState({ mode: 'Pan', display: 'Markers', tileOverlays: [{ key: 'topo', sourceId: 'topo', visible: true, minScale: 1000 }] });
  assert.equal(layers.get('tile-ov-topo').visibility, 'none');
  window.sdeMap.retryTiles();
  assert.equal(layers.get('tile-ov-topo').visibility, 'none');
});

test('box selection hits markers on a repeated world', () => {
  const { window, handlers, messages } = setup();
  window.sdeMap.applyState({ mode: 'Select', markers: [{ id: 'inside', lon: 10, lat: 10 }, { id: 'outside', lon: 70, lat: 10 }] });
  handlers['map:mousedown']({ button: 0, clientX: 1, clientY: 1, preventDefault() {} });
  handlers.mouseup({ clientX: 20, clientY: 20 });
  assert.deepEqual(messages.find(m => m.type === 'areaSelected').ids, ['inside']);
});

test('a box on a repeated world crosses the date line and keeps its area continuous', () => {
  const { window, handlers, mapHandlers, messages, timers } = setup(541, 530);
  mapHandlers.moveend[0]();
  timers[0]();
  assert.deepEqual(messages.find(m => m.type === 'viewChanged'), {
    type: 'viewChanged', centerLon: -179, centerLat: 10, zoom: 4, minLon: -199, minLat: 0, maxLon: -159, maxLat: 20,
  });
  window.sdeMap.applyState({ mode: 'Select', markers: [
    { id: 'west', lon: 179, lat: 10 }, { id: 'east', lon: -179, lat: 10 }, { id: 'greenwich', lon: 0, lat: 10 },
  ] });
  handlers['map:mousedown']({ button: 0, clientX: 5, clientY: 5, preventDefault() {} });
  handlers.mouseup({ clientX: 15, clientY: 15 });
  const box = messages.find(m => m.type === 'areaSelected');
  assert.deepEqual(box.ids, ['west', 'east']);
  assert.deepEqual(box.corners.map(p => p.lon), [175, 175, 185, 185]);
});

test('the native bridge stamps gestures, keyboard commands and sketches with the edit context', () => {
  const { window, messages, postEdit } = setup();
  window.sdeMap.applyState({ mode: 'Edit', edit: { session: 'one', layerKey: 'l', revision: 6, shape: { id: 25 } } });
  for (const type of ['editDeleteVertex', 'editMoveShape', 'editSave', 'sketchChanged', 'shortcut']) {
    postEdit({ type });
    assert.deepEqual(messages.pop(), { type, editSession: 'one', editLayer: 'l', editFeature: 25, editRevision: 6 });
  }
});
