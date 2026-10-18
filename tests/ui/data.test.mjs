import test from 'node:test';
import assert from 'node:assert/strict';
import { makeCatalog, catalogStats, filterAndSort, compareCatalogs, TOP, UP } from '../../RobloxTrendsWebApi/wwwroot/app/data.mjs';
const run = {
  charts: [
    { sortId: TOP, fetchedAtUtc: '2026-10-18T05:00:00Z', games: [
      { universeId: 14, rootPlaceId: 30, name: 'Alpha', position: 1, playerCount: 100, genre: 'Survival' },
      { universeId: 28, rootPlaceId: 42, name: 'Beta', position: 2, playerCount: 0, genre: 'Simulation' },
    ] },
    { sortId: UP, games: [
      { universeId: 14, rootPlaceId: 30, name: 'Alpha', position: 8, playerCount: null, genre: 'Survival' },
      { universeId: 99, rootPlaceId: null, name: 'Gamma', position: 3, playerCount: null },
    ] },
  ],
};
test('union by universe id preserves chart membership, rank, and zero CCU', () => {
  const rows=makeCatalog(run); const stats=catalogStats(rows);
  assert.deepEqual(stats,{ unique:3,top:2,up:2,both:1 });
  const alpha=rows.find(r=>r.id==='14');
  assert.equal(alpha.membership[TOP].position,1);
  assert.equal(alpha.membership[UP].position,8);
  assert.equal(rows.find(r=>r.id==='28').ccu,0);
  assert.equal(rows.find(r=>r.id==='99').ccu,null);
});
test('null CCU always sorts below numeric measurements', () => {
  const rows=makeCatalog(run);
  assert.deepEqual(filterAndSort(rows,{sort:'ccu',direction:'asc'}).map(r=>r.id),['28','14','99']);
  assert.deepEqual(filterAndSort(rows,{sort:'ccu',direction:'desc'}).map(r=>r.id),['14','28','99']);
});
test('rank sort keeps games not in the selected chart at the end', () => {
  assert.deepEqual(filterAndSort(makeCatalog(run),{sort:'up',direction:'asc'}).map(r=>r.id),['99','14','28']);
});
test('filters by name/id, membership intersection and exact genre', () => {
  const rows=makeCatalog(run);
  assert.deepEqual(filterAndSort(rows,{collection:'both'}).map(r=>r.id),['14']);
  assert.deepEqual(filterAndSort(rows,{query:'28'}).map(r=>r.id),['28']);
  assert.deepEqual(filterAndSort(rows,{query:'ALPH'}).map(r=>r.id),['14']);
  assert.deepEqual(filterAndSort(rows,{genre:'Survival'}).map(r=>r.id),['14']);
});
test('comparison describes slice-only membership, not confirmed disappearance', () => {
  const current=makeCatalog(run); const before=[current[1],{ id:'101'}];
  const comparison=compareCatalogs(current,before);
  assert.deepEqual(comparison.onlyCurrent.map(r=>r.id),['14','99']);
  assert.deepEqual(comparison.shared.map(r=>r.id),['28']);
  assert.deepEqual(comparison.onlyPrevious.map(r=>r.id),['101']);
});
