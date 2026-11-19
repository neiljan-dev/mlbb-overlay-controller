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
      const score = saved && saved.a === a && saved.b === b ? saved.score : null;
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
