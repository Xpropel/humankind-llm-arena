// Run with node tests/observed-values.cjs. Test the actual browser functions with a
// minimal DOM, without loading any archived matches or starting the web service.
const assert = require('node:assert/strict');
const { readFileSync } = require('node:fs');
const source = readFileSync(require('node:path').join(__dirname, '../wwwroot/app.js'), 'utf8');
function block(from, to) {
  const start = source.indexOf('  function ' + from + '(');
  const end = source.indexOf('  function ' + to + '(', start);
  assert(start >= 0 && end > start, from);
  return source.slice(start, end);
}
const board = { style: {}, querySelectorAll: () => [] };
const state = { dashboard: { empires: [] } };
const api = new Function('state', 'board', `
  const document = { getElementById: () => board }, window = { innerWidth: 1200 }, AFFINITY_LABELS = {}, METRIC_META = {};
  function updateScrubberVisuals() {}
  function syncDockTopOffset() {}
  function getActiveEmpires() { return state.dashboard.empires; }
  function empStyle() { return { short: 'A', rawHex: '#fff', color: '#222' }; }
  ${block('decodeTimelineFrame', 'findNearestFrameIndex')}
  ${block('patchTopHeaderAndScoreboard', 'focusEmpireAndInspect')}
  ${block('renderCausalDossier', 'renderInflectionList')}
  ${block('esc', 'signedDec')}
  return { decodeTimelineFrame, patchTopHeaderAndScoreboard, metricDelta, metricSegments, renderCausalDossier };
`)(state, board);

const zero = Array(21).fill(0);
const timeline = { frames: [{ t: 1, e: [[0]] }, { t: 2, e: [zero] }] };
const missing = api.decodeTimelineFrame(timeline, 0).empires[0];
const measured = api.decodeTimelineFrame(timeline, 1).empires[0];
for (const key of ['fame', 'fameRank', 'eraIndex', 'eraStarsCount', 'eraStarsRequired', 'cityCap', 'stability']) {
  assert.equal(missing[key], null, key);
  assert.equal(measured[key], 0, key);
}
assert.equal(measured.fameDelta, null);
state.dashboard.empires = [missing];
api.patchTopHeaderAndScoreboard();
assert.match(board.innerHTML, /Era Stars —\/—/);
assert.match(board.innerHTML, /#—/);
assert.doesNotMatch(board.innerHTML, /100%|NaN|null|undefined|star-pip /);
state.dashboard.empires = [measured];
api.patchTopHeaderAndScoreboard();
assert.match(board.innerHTML, /Era Stars 0\/0/);
assert.match(board.innerHTML, /#1/);
assert.match(board.innerHTML, />0%<\/span>/);
const history = [0, null, 34, 0, 4].map((stability, i) => ({
  turn: i === 4 ? 7 : i + 1, empires: { 0: { stability } }
}));
const diff = i => api.metricDelta(history[i - 1], history[i], 0, 'stability');
assert.deepEqual(history.map((_, i) => diff(i)), [null, null, null, -34, null]);
const curves = api.metricSegments(history, 0, 'stability', x => x, y => y);
assert.deepEqual(curves.map(c => c.map(p => p.y)), [[0], [34, 0], [4]]);
api.renderCausalDossier(history, 2, 'stability', [0]);
assert.match(board.innerHTML, /No comparison/);
assert.doesNotMatch(board.innerHTML, /Unchanged|Recurring output/);
console.log('Dashboard missing, zero, rank, replay, chart gaps and deltas passed');
