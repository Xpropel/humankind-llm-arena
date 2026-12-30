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
  const document = {
    getElementById: () => board,
    createElement: tag => {
      if (tag !== 'option') throw Error('Unexpected element');
      return {dataset: {}, set innerHTML(value) { throw Error('Run labels must use textContent'); }};
    }
  }, window = { innerWidth: 1200 }, AFFINITY_LABELS = {}, METRIC_META = {};
  function updateScrubberVisuals() {}
  function syncDockTopOffset() {}
  function getActiveEmpires() { return state.dashboard.empires; }
  function empStyle() { return { short: 'A', rawHex: '#fff', color: '#222' }; }
  ${block('decodeTimelineFrame', 'findNearestFrameIndex')}
  ${block('patchTopHeaderAndScoreboard', 'focusEmpireAndInspect')}
  ${block('renderCausalDossier', 'renderInflectionList')}
  ${block('esc', 'signedDec')}
  ${block('runChoiceText', 'getSelectedCompareRunIds')}
  return { decodeTimelineFrame, patchTopHeaderAndScoreboard, metricDelta, metricSegments, renderCausalDossier,
           setRunChoices, refreshRunChoice };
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
// Exercise the actual menu creation and selected-row refresh with two matching turn counts.
const runs = [
  {runId:'A-000000000001', runName:'<One> & "quoted"', status:'Running', lastTurn:8, maxTurns:20},
  {runId:'B-000000000002', runName:'Second', status:'Running', lastTurn:8, maxTurns:20},
  {runId:'unnamed', runName:' ', status:'Completed', lastTurn:0, maxTurns:20}
];
const select = {
  replaceChildren(...rows) { this.options = rows; },
  get selectedOptions() { return this.options.filter(x => x.value === this.value); }
};
api.setRunChoices(select, runs);
const [one,two,unnamed] = select.options;
assert.equal(one.textContent, '● Live <One> & "quoted" [000000000001] · T8/20');
assert.equal(two.textContent, '● Live Second [000000000002] · T8/20');
assert.equal(unnamed.textContent, '○ Archived unnamed · T0/20');
const fresh = i => ({runId:runs[i].runId, status:'Completed', liveTurn:9, maxTurns:21});
select.value = runs[0].runId;
api.refreshRunChoice(select, fresh(0));
assert.equal(one.textContent, '○ Archived <One> & "quoted" [000000000001] · T9/21');
select.value = runs[1].runId;
api.refreshRunChoice(select, {...fresh(0),liveTurn:17});
assert.equal(two.textContent, '● Live Second [000000000002] · T8/20');
api.refreshRunChoice(select, fresh(1));
select.value = runs[0].runId;
api.refreshRunChoice(select, fresh(0));
assert.equal(one.textContent, '○ Archived <One> & "quoted" [000000000001] · T9/21');
assert.equal(two.textContent, '○ Archived Second [000000000002] · T9/21');
assert.deepEqual(select.options.map(o => [o.value,o.title]), runs.map(r => [r.runId,r.runId]));
api.setRunChoices(select, ['alpha','beta'].map(id => ({...runs[0], runId:id+'-same-suffix0',runName:'Same'})));
assert.equal(select.options[0].value.slice(-12),select.options[1].value.slice(-12));
assert.notEqual(select.options[0].textContent,select.options[1].textContent);
select.value = select.options[0].value;
api.refreshRunChoice(select, {runId:select.value, status:'Running', liveTurn:null, maxTurns:0});
assert(select.options[0].textContent.endsWith(' · T—/0'));
console.log('Dashboard missing, zero, rank, replay, chart gaps, deltas and match identity passed');
