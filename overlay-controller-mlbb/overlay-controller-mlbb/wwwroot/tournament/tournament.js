'use strict';
const $ = id => document.getElementById(id);
const storageKey = 'mlbb.bracket.v2';
let bracket, renaming, completedSeries;
const host = window.chrome?.webview;

function nextFixture(excludedKey) {
  const next = playoffRounds(bracket).flat().find(match => match.key !== excludedKey &&
    match.a != null && match.b != null && match.winner == null);
  return next ? bracket.teams[next.a] + ' vs ' + bracket.teams[next.b] : null;
}

function publishResult(match, fixture, score, draftKey) {
  if (match.score?.[0] === score[0] && match.score?.[1] === score[1]) return;
  if (!confirm('Publish ' + fixture.first + ' ' + score.join('–') + ' ' + fixture.second + ' to the bracket?')) return;
  const next = structuredClone(bracket);
  next.playoffScores[match.key] = {a: match.a, b: match.b, score};
  const invalid = playoffRounds(next).flat().filter(item => next.playoffScores[item.key] && !item.score);
  if (invalid.length && !confirm('This changes later participants and clears ' + invalid.length + ' later result(s). Continue?')) return;
  for (const item of invalid) delete next.playoffScores[item.key];
  try {
    save(next);
    drafts.delete(draftKey);
    draw();
    rememberDrafts();
    $('notice').textContent = 'Series result published.';
    host.postMessage({action: 'published', bracketId: fixture.bracketId, key: match.key, next: nextFixture(match.key)});
  } catch (error) { $('error').textContent = 'Could not publish the series. ' + error.message; }
}
const drafts = new Map();
const draftStorage = storageKey + '.drafts';
const formats = ['BO1', 'BO3', 'BO5', 'BO7'];

function rememberDrafts() {
  try {
    const teams = $('setup').hidden ? null : $('teams').value;
    if (teams == null && !drafts.size) localStorage.removeItem(draftStorage);
    else localStorage.setItem(draftStorage, JSON.stringify({teams, scores: [...drafts]}));
  } catch {
    $('error').textContent = 'Draft changes could not be stored. Save scores before leaving the bracket.';
  }
}
function countSeeds() {
  const count = $('teams').value.split(/\r?\n/).filter(s => s.trim()).length;
  $('seed-count').textContent = count === 1 ? '1 team' : count + ' teams';
}
$('teams').oninput = () => { countSeeds(); rememberDrafts(); };
$('round-picker').onchange = () => {
  const col = $('rounds').children[$('round-picker').selectedIndex];
  if (col) $('board').scrollLeft += col.getBoundingClientRect().left - $('board').getBoundingClientRect().left - 16;
};

function node(parent, tag, text, className) {
  const element = document.createElement(tag);
  element.textContent = text;
  if (className) element.className = className;
  parent.append(element);
  return element;
}

function save(next) {
  const json = JSON.stringify(next);
  if (bracket) {
    try { localStorage.setItem(storageKey + '.previous', JSON.stringify(bracket)); }
    catch (error) { if (error.name !== 'QuotaExceededError') throw error; }
  }
  localStorage.setItem(storageKey, json);
  bracket = next;
  $('error').textContent = '';
}
function setup() {
  $('board').hidden = $('new').hidden = $('jump').hidden = true;
  $('summary').textContent = 'Single elimination';
  $('notice').textContent = '';
  countSeeds();
  $('setup').hidden = false;
  $('cancel').hidden = !bracket;
  $('teams').focus();
}
$('new').onclick = () => { $('teams').value = ''; setup(); };
$('cancel').onclick = () => { draw(); rememberDrafts(); $('new').focus(); };
$('setup').onsubmit = event => {
  event.preventDefault();
  try {
    const teams = $('teams').value.split(/\r?\n/).map(s => s.trim()).filter(Boolean);
    if (!teams.length) throw Error('Enter at least one team.');
    if (new Set(teams.map(s => s.toLowerCase())).size !== teams.length) throw Error('Each team needs a unique name.');
    if (bracket && !confirm('Replace the current bracket and its scores?')) return;
    save({id: crypto.randomUUID(), teams, seeds:teams.map((_,i) => i), playoffScores:{}});
    drafts.clear();
    draw();
    $('board').scrollTo(0,0);
    $('board').focus();
    rememberDrafts();
  } catch (e) { $('error').textContent = e.message; }
};

function openName(id) {
  renaming = id;
  $('team-name').value = bracket.teams[id];
  $('name-error').textContent = '';
  $('rename').showModal();
  $('team-name').select();
}
$('close').onclick = () => $('rename').close();
$('rename-form').onsubmit = event => {
  event.preventDefault();
  const name = $('team-name').value.trim();
  if (!name || bracket.seeds.some(id => id !== renaming && bracket.teams[id].toLowerCase() === name.toLowerCase())) {
    $('name-error').textContent = 'Enter a unique team name.';
    return;
  }
  try {
    const next = structuredClone(bracket);
    next.teams[renaming] = name;
    save(next);
    $('rename').close();
    draw();
    document.querySelector('[data-team="' + renaming + '"]')?.focus({preventScroll:true});
  } catch (e) { $('name-error').textContent = e.message; }
};

function commit(match, inputs, draftKey) {
  const values = inputs.map(input => input.value);
  const empty = values.every(value => value === '');
  const scores = inputs.map(input => input.valueAsNumber);
  if (!empty && (!scores.every(Number.isSafeInteger) || scores[0] === scores[1])) {
    inputs[1].setCustomValidity('Enter a score for each team and a decisive winner, or clear both scores.');
    inputs[1].reportValidity();
    return;
  }
  const next = structuredClone(bracket);
  if (empty) delete next.playoffScores[match.key];
  else next.playoffScores[match.key] = {a:match.a,b:match.b,score:scores};
  const invalid = playoffRounds(next).flat().filter(m => next.playoffScores[m.key] && !m.score);
  if (invalid.length && !confirm('This change clears ' + invalid.length + ' later result(s) because the participants change. Continue?')) return;
  for (const m of invalid) delete next.playoffScores[m.key];
  try {
    save(next);
    drafts.delete(draftKey);
    draw();
    rememberDrafts();
    $('notice').textContent = empty ? 'Score cleared.' : 'Score saved.';
    const savedCard = document.getElementById('match-' + match.key);
    savedCard.classList.add('just-saved');
    savedCard.querySelector('input')?.focus({preventScroll:true});
  } catch (e) { $('error').textContent = 'Could not save the score. ' + e.message; }
}

function matchCard(slot, match, seeds, activeDrafts) {
  const playable = match.a != null && match.b != null;
  const form = node(slot,'form','','card');
  form.id = 'match-' + match.key;
  const draftKey = [match.key,match.a,match.b].join(':');
  activeDrafts.add(draftKey);
  const inputs = [];
  for (const [index,id] of [match.a,match.b].entries()) {
    const row = node(form,'div','','team');
    node(row,'span',seeds.get(id) ?? '', 'seed');
    if (id == null) {
      node(row,'span',id === null ? 'Bye' : 'Awaiting winner','pending');
      continue;
    }
    const name = bracket.teams[id];
    const button = node(row,'button',name,'name');
    button.type = 'button';
    button.dataset.team = id;
    button.title = 'Rename ' + name;
    button.setAttribute('aria-label',button.title);
    button.onclick = () => openName(id);
    if (match.winner === id) {
      row.classList.add('winner');
      button.setAttribute('aria-label', name + ', winner. Rename team');
    }
    if (playable) {
      const input = node(row,'input','','score');
      input.type = 'number';
      input.min = '0';
      input.max = '999';
      input.placeholder = '–';
      input.value = drafts.get(draftKey)?.[index] ?? match.score?.[index] ?? '';
      input.setAttribute('aria-label','Score for ' + name + ' against ' + bracket.teams[index ? match.a : match.b]);
      inputs.push(input);
    }
  }
  if (!playable) return;
  const submit = node(form,'button','Save score','save primary');
  submit.hidden = !drafts.has(draftKey);
  form.oninput = () => {
    inputs[1].setCustomValidity('');
    drafts.set(draftKey,inputs.map(input => input.value));
    submit.hidden = false;
    rememberDrafts();
    $('notice').textContent = 'Score draft. Press Enter or Save score to apply it.';
  };
  form.onsubmit = event => { event.preventDefault(); commit(match,inputs,draftKey); };
  if (!host) return;
  const footer = node(form, 'div', '', 'fixture-actions');
  const format = node(footer, 'select', '');
  format.setAttribute('aria-label', 'Series format for ' + bracket.teams[match.a] + ' versus ' + bracket.teams[match.b]);
  for (const value of formats) node(format, 'option', value);
  const savedFormat = bracket.formats?.[draftKey];
  format.value = formats.includes(savedFormat) ? savedFormat : 'BO3';
  format.onchange = () => {
    try { save({...bracket, formats: {...bracket.formats, [draftKey]:format.value}}); }
    catch (error) { $('error').textContent = error.message; }
  };
  const open = node(footer, 'button', 'Open match');
  open.type = 'button';
  open.onclick = () => {
    try {
      if (!bracket.id) save({...bracket, id: crypto.randomUUID()});
      host.postMessage({action: 'open', format: format.value, next: nextFixture(match.key), fixture: {
        bracketId: bracket.id, key: match.key, firstId: match.a, secondId: match.b,
        first: bracket.teams[match.a], second: bracket.teams[match.b]
      }});
    } catch (error) { $('error').textContent = error.message; }
  };
  const score = resultForFixture(bracket, match, completedSeries);
  if (!score || score[0] === match.score?.[0] && score[1] === match.score?.[1]) return;
  const publish = node(footer, 'button', 'Publish ' + score.join('–'), 'primary');
  publish.type = 'button';
  publish.onclick = () => publishResult(match, completedSeries.fixture, score, draftKey);
}

function draw() {
  $('setup').hidden = true;
  $('board').hidden = $('new').hidden = $('jump').hidden = false;
  const rounds = playoffRounds(bracket);
  const seeds = new Map(bracket.seeds.map((id,i) => [id,i+1]));
  const winner = rounds.length ? rounds.at(-1)[0].winner : bracket.seeds[0];
  const scored = rounds.flat().filter(match => match.score).length;
  $('summary').textContent = seeds.size + (seeds.size === 1 ? ' team' : ' teams') + ' · ' + scored + ' of ' + (seeds.size - 1) + ' matches scored';
  $('notice').textContent = 'Choose a team name to rename it. Press Enter in a score field to save.';
  const selectedRound = $('round-picker').selectedIndex;
  $('round-picker').replaceChildren();
  const board = $('rounds');
  const activeDrafts = new Set();
  board.replaceChildren();
  function column(title, height, extra = '') {
    const col = node(board,'section','','round ' + extra);
    col.style.setProperty('--step',height + 'px');
    node(col,'h2',title);
    node($('round-picker'),'option',title);
    return col;
  }
  rounds.forEach((matches,round) => {
    const title = ({1:'Final',2:'Semifinals',4:'Quarterfinals'})[matches.length] || 'Round of ' + matches.length*2;
    const col = column(title,116 * 2**round,matches.length === 1 ? 'final' : '');
    matches.forEach((match,i) => {
      const slot = node(col,'div','','slot');
      if (matches.length > 1) slot.classList.add('feed',i%2 ? 'lower' : 'upper');
      matchCard(slot,match,seeds,activeDrafts);
    });
  });
  for (const key of drafts.keys()) if (!activeDrafts.has(key)) drafts.delete(key);
  const champion = column('Champion',116 * Math.max(1,rounds[0]?.length ?? 1));
  const slot = node(champion,'div','','slot');
  const card = node(slot,winner == null ? 'div' : 'button',winner == null ? 'Awaiting final' : bracket.teams[winner],'card champion');
  $('round-picker').selectedIndex = Math.max(0, Math.min(selectedRound, rounds.length));
  if (winner != null) { card.title = 'Rename ' + bracket.teams[winner]; card.onclick = () => openName(winner); }
}

function readBracket(key) {
  const raw = localStorage.getItem(key);
  if (raw == null) return null;
  const value = JSON.parse(raw);
  if (!Array.isArray(value?.teams) || !value.teams.length ||
      !value.teams.every(name => typeof name === 'string' && name.trim())) throw Error('Invalid team list.');
  const seeds = value.seeds ?? value.teams.map((_, i) => i);
  if (!Array.isArray(seeds) || !seeds.length || new Set(seeds).size !== seeds.length ||
      !seeds.every(i => Number.isInteger(i) && i >= 0 && i < value.teams.length)) throw Error('Invalid seed order.');
  const scores = value.playoffScores ?? {};
  if (typeof scores !== 'object' || Array.isArray(scores)) throw Error('Invalid match results.');
  return {id: typeof value.id === "string" ? value.id : null, teams: value.teams, seeds, playoffScores: scores,
    formats: value.formats && typeof value.formats === "object" ? value.formats : {}};
}

let readError = '';
for (const key of [storageKey, storageKey + '.previous', 'mlbb.tournament.v1']) {
  try {
    const saved = readBracket(key);
    if (!saved) continue;
    bracket = saved;
    break;
  } catch (e) { readError = e.message; }
}
let setupDraft = null;
try {
  const stored = JSON.parse(localStorage.getItem(draftStorage) || 'null');
  if (typeof stored?.teams === 'string') setupDraft = stored.teams;
  for (const [key, values] of stored?.scores ?? []) {
    if (typeof key === 'string' && Array.isArray(values) && values.length === 2) drafts.set(key,values);
  }
} catch { /* Committed results are independent of the disposable score drafts. */ }
if (bracket && setupDraft == null) draw();
else { $('teams').value = setupDraft ?? ''; setup(); }
if (readError) $('error').textContent = bracket
  ? 'Recovered a previous bracket. The latest save could not be read.'
  : 'Could not open the saved bracket. ' + readError;

if (host) {
  host.addEventListener('message', event => {
    if (event.data.error) { $('error').textContent = event.data.error; return; }
    completedSeries = event.data.series;
    if (bracket && $('setup').hidden) draw();
  });
  host.postMessage({action: 'ready'});
}
