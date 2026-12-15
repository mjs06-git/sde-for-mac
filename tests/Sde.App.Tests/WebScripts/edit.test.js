const { test } = require('node:test');
const assert = require('node:assert/strict');
const fs = require('node:fs');
const vm = require('node:vm');
const path = require('node:path');

const source = fs.readFileSync(path.join(__dirname, '../../../src/Sde.App/Maps/Web/edit.js'), 'utf8');

function setup() {
  const window = {};
  vm.runInNewContext(source, { window, setTimeout });
  const shape = { id: 1, kind: 'Point', vertices: [{ part: 0, ring: 0, index: 0, lon: 1, lat: 2 }], mids: [] };
  const state = { mode: 'Edit', edit: { layerKey: 'a', tool: 'Change', shape }, theme: 'light', sketch: 'None' };
  const pan = { enabled: true, enable() { this.enabled = true; }, disable() { this.enabled = false; } };
  let data;
  const map = {
    dragPan: pan,
    getCenter: () => ({ lng: 361 }),
    project: ([x, y]) => ({ x, y }),
    unproject: ([x, y]) => ({ lng: x, lat: y }),
    getSource: () => ({ setData: value => { data = value; } }),
    getLayer: () => false,
  };
  const messages = [];
  const editor = window.sdeEditor({ map, post: m => messages.push(m), getState: () => state, suppressClick() {}, wrapLon: x => ((x + 180) % 360 + 360) % 360 - 180 });
  editor.sync();
  return { state, shape, pan, editor, messages, data: () => data };
}

test('repeated-world drag cancels when the shape disappears', () => {
  const { state, pan, editor, messages } = setup();
  assert.equal(editor.mousedown({ button: 0, preventDefault() {} }, { x: 361, y: 2 }), true);
  assert.equal(pan.enabled, false);
  state.edit.shape = null;
  editor.sync();
  assert.equal(editor.dragging(), false);
  assert.equal(pan.enabled, true);
  assert.equal(editor.mousemove({ x: 370, y: 2 }), false);
  assert.equal(editor.mouseup({ x: 370, y: 2 }), false);
  assert.equal(messages.length, 0);
});

test('the server response replaces the drop preview immediately', () => {
  const { state, pan, editor, data } = setup();
  editor.mousedown({ button: 0, preventDefault() {} }, { x: 361, y: 2 });
  editor.mousemove({ x: 371, y: 2 });
  editor.mouseup({ x: 371, y: 2 });
  assert.equal(pan.enabled, true);
  assert.equal(data().features[0].geometry.coordinates[0], 11);
  state.edit.shape = { ...state.edit.shape, vertices: [{ part: 0, ring: 0, index: 0, lon: 8, lat: 2 }] };
  editor.sync();
  assert.equal(data().features[0].geometry.coordinates[0], 8);
});

test('a shape cleared before sync also cancels an active drag', () => {
  const { state, pan, editor } = setup();
  editor.mousedown({ button: 0, preventDefault() {} }, { x: 361, y: 2 });
  state.edit.shape = null;
  assert.equal(editor.mousemove({ x: 370, y: 2 }), false);
  assert.equal(pan.enabled, true);
});


test('a shape cleared just before mouseup does not submit the old drag', () => {
  const { state, pan, editor, messages } = setup();
  editor.mousedown({ button: 0, preventDefault() {} }, { x: 361, y: 2 });
  editor.mousemove({ x: 370, y: 2 });
  state.edit.shape = null;
  assert.equal(editor.mouseup({ x: 370, y: 2 }), false);
  assert.equal(pan.enabled, true);
  assert.equal(messages.length, 0);
});

test('a drag of a straddling shape keeps its outline and endpoints in one world', () => {
  const { state, editor, messages, data } = setup();
  state.edit.shape = {
    id: 2, kind: 'Polygon',
    vertices: [[175, 0], [185, 0], [185, 40], [175, 40]].map(([lon, lat], index) => ({ lon, lat, index, part: 0, ring: 0 })),
    mids: [],
  };
  editor.sync();
  assert.equal(editor.mousedown({ button: 0, preventDefault() {} }, { x: 537, y: 20 }), true);
  editor.mousemove({ x: 547, y: 20 });
  assert.deepEqual(JSON.parse(JSON.stringify(data().features[0].geometry.coordinates[0])),
    [[-175, 0], [-165, 0], [-165, 40], [-175, 40], [-175, 0]]);
  editor.mouseup({ x: 547, y: 20 });
  assert.deepEqual({ ...messages[0] }, { type: 'editMoveShape', fromLat: 20, fromLon: 177, toLat: 20, toLon: 187 });
});

test('a wide polygon is draggable on both sides but its hole stays empty', () => {
  const { state, editor, data } = setup();
  const ring = (west, east, south, north, ring) => [[west, south], [east, south], [east, north], [west, north]]
    .map(([lon, lat], index) => ({ lon, lat, index, part: 0, ring }));
  state.edit.shape = {
    id: 2, kind: 'Polygon', mids: [],
    vertices: [...ring(-100, 100, 0, 60, 0), ...ring(50, 90, 10, 50, 1)],
  };
  editor.sync();
  const event = { button: 0, preventDefault() {} };
  assert.equal(editor.mousedown(event, { x: 70, y: 30 }), false);
  assert.equal(editor.mousedown(event, { x: 95, y: 30 }), true);
  editor.mousemove({ x: 100, y: 30 });
  const [shell, hole] = data().features[0].geometry.coordinates;
  assert.equal(shell[0][0], -95);
  assert.equal(shell[1][0] - shell[0][0], 200);
  assert.equal(hole[0][0], 55);
});

const down = { button: 0, preventDefault() {} };
const del = { key: 'Delete', preventDefault() {} };

test('undo during a corner drag releases pan and drops current and late snap rings', () => {
  const { state, editor, shape, pan, data, messages } = setup();
  shape.kind = 'Line';
  shape.vertices.push({ part: 0, ring: 0, index: 1, lon: 30, lat: 2 }, { part: 0, ring: 0, index: 2, lon: 60, lat: 2 });
  Object.assign(state.edit, { session: 'first', revision: 10, snap: true });
  editor.sync();
  assert.equal(editor.mousedown(down, { x: 60, y: 2 }), true);
  editor.mousemove({ x: 66, y: 2 });
  editor.showSnap(3, 66, messages[0].probe);
  const hasRing = () => data().features.some(f => f.properties.k === 'snap');
  assert.equal(hasRing(), true);
  editor.mousemove({ x: 67, y: 2 });
  shape.vertices.pop();
  state.edit.revision++;
  editor.sync();
  assert.equal(hasRing(), false);
  assert.equal(pan.enabled, true);
  assert.equal(editor.mousemove({ x: 70, y: 2 }), false);
  assert.equal(editor.mouseup({ x: 70, y: 2 }), false);
  editor.showSnap(3, 67, messages[1].probe);
  assert.equal(hasRing(), false);
  assert.equal(editor.mousedown(down, { x: 30, y: 2 }), true);
  editor.mousemove({ x: 40, y: 2 });
  assert.deepEqual(messages.map(m => m.type), ['editProbe', 'editProbe', 'editProbe']);
});

for (const key of ['layerKey', 'session', 'revision']) {
  test('a different ' + key + ' cancels a drag of the same feature id', () => {
    const { state, editor, pan, messages } = setup();
    editor.mousedown(down, { x: 1, y: 2 });
    editor.mousemove({ x: 12, y: 2 });
    state.edit[key] = 'other';
    editor.sync();
    assert.equal(pan.enabled, true);
    assert.equal(editor.mouseup({ x: 12, y: 2 }), false);
    assert.equal(messages.length, 0);
  });
}

test('Delete after a split cannot target a new corner at the old index or the whole polygon', () => {
  const { state, editor, shape, messages, data } = setup();
  shape.kind = 'Polygon';
  shape.vertices = [[130, 0], [170, 0], [170, 40], [130, 40]].map(([lon, lat], index) => ({ lon, lat, index, part: 0, ring: 0 }));
  editor.sync();
  editor.mousedown(down, { x: 130, y: 0 });
  editor.mouseup({ x: 130, y: 0 });
  editor.mousedown(down, { x: 150, y: 20 });
  editor.mousemove({ x: 165, y: 20 });
  editor.mouseup({ x: 165, y: 20 });
  shape.vertices[0].lon = 180;
  state.edit.revision = 2;
  editor.sync();
  editor.key(del);
  assert.equal(data().features.some(f => f.properties.sel), false);
  assert.deepEqual(messages.map(m => m.type), ['editMoveShape']);
});

test('the moving outline uses both original rings without a date line closure', () => {
  const { state, editor, data } = setup();
  const path = (a, b, c, d, ring) => [[a, c], [b, c], [b, d], [a, d]].map(([lon, lat], index) => ({ part: 0, ring, index, lon, lat }));
  state.edit.shape = { id: 1, kind: 'Polygon', mids: [], vertices: [...path(140, 200, 0, 60, 0), ...path(165, 190, 20, 40, 1)] };
  editor.sync();
  assert.equal(editor.mousedown(down, { x: 150, y: 30 }), true);
  editor.mousemove({ x: 155, y: 30 });
  const outline = data().features.find(f => f.geometry.type === 'MultiLineString');
  assert.equal(outline.geometry.coordinates.length, 2);
  for (const ring of outline.geometry.coordinates) {
    assert.equal(ring.length, 5);
    assert.equal(ring.some(([lon]) => Math.abs(lon) === 180), false);
  }
});
