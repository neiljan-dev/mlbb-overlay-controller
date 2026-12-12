'use strict';

function playoffRounds(t) {
  if (!t.seeds || t.seeds.length < 2) return [];
  let order = [0,1];
  while (order.length < t.seeds.length) {
    const last = order.length * 2 - 1;
    order = order.flatMap(seed => [seed,last-seed]);
  }
  // null is a bye. undefined means the preceding match is still undecided.
  let slots = order.map(seed => t.seeds[seed] ?? null);
  const rounds = [];
  while (slots.length > 1) {
    const round = [], winners = [];
    for (let i = 0; i < slots.length; i += 2) {
      const a = slots[i], b = slots[i+1];
      const key = rounds.length + '-' + (i/2);
      const saved = t.playoffScores[key];
      const scores = saved?.score;
      const valid = a != null && b != null && saved?.a === a && saved?.b === b &&
        Array.isArray(scores) && scores.length === 2 && scores[0] !== scores[1] &&
        scores.every(value => Number.isSafeInteger(value) && value >= 0 && value <= 999);
      const score = valid ? scores : null;
      let winner;
      if (a === null) winner = b;
      else if (b === null) winner = a;
      else if (score) winner = score[0] > score[1] ? a : b;
      round.push({a,b,key,score,winner});
      winners.push(winner);
    }
    rounds.push(round);
    slots = winners;
  }
  return rounds;
}

function resultForFixture(bracket, match, series) {
  const fixture = series?.fixture;
  if (!bracket.id || fixture?.bracketId !== bracket.id || fixture.key !== match.key ||
      fixture.firstId !== match.a || fixture.secondId !== match.b) return null;
  const score = [series.firstScore, series.secondScore];
  return score.every(value => Number.isInteger(value) && value >= 0 && value <= 4) && score[0] !== score[1]
    ? score : null;
}
