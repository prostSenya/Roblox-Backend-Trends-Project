import test from 'node:test';
import assert from 'node:assert/strict';
import { makeCatalog, catalogStats, filterAndSort, sortDescriptors, genreMemberships, groupMatch, compareCatalogs, TOP, UP } from '../../RobloxTrendsWebApi/wwwroot/app/data.mjs';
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
  assert.deepEqual(stats,{ unique:3,top:2,up:2,both:1,genre:0 });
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

const genreCatalog = {
  sorts: [
    { sortId: TOP, displayName: 'Top Trending', kind: 'general' },
    { sortId: UP, displayName: 'Up-and-Coming', kind: 'general' },
    { sortId: 'trending-in-strategy', displayName: 'Trending in Strategy', kind: 'genre', genre: 'Strategy' },
    { sortId: 'trending-in-simulation', displayName: 'Trending in Simulation', kind: 'genre', genre: 'Simulation' },
  ],
  genres: [{ name: 'Education', sortId: null }],
};
const genreRun = {
  planVersion: 2,
  charts: [
    ...run.charts,
    { sortId: 'trending-in-strategy', displayName: 'Trending in Strategy', kind: 'genre', sortGenre: 'Strategy', status: 'available', coverage: 'returned_slice_no_pagination', games: [
      { universeId: 700, position: 5, name: 'Only Genre', playerCount: 80, genre: 'Adventure', genreL2: 'Action RPG' },
      { universeId: 14, position: 12, name: 'Alpha', playerCount: 100, genre: 'Survival' },
    ] },
    { sortId: 'trending-in-simulation', kind: 'genre', sortGenre: 'Simulation', status: 'unavailable', coverage: 'unknown', reasonCode: 'http_429', games: [] },
  ],
};
test('genres add unique universes without losing the general memberships', () => {
  const rows = makeCatalog(genreRun, genreCatalog);
  const stats = catalogStats(rows);
  assert.deepEqual(stats, { unique: 4, top: 2, up: 2, both: 1, genre: 2 });
  const genreOnly = rows.find(r => r.id === '700');
  assert.equal(genreOnly.genre, 'Adventure'); // NOT Strategy: membership != taxonomy
  assert.equal(genreOnly.genreL2, 'Action RPG');
  assert.deepEqual(genreMemberships(genreOnly).map(([id]) => id), ['trending-in-strategy']);
  assert.equal(genreOnly.membership['trending-in-strategy'].position, 5);
  assert.equal(rows.find(r => r.id === '14').membership[TOP].position, 1);
});
test('filter by source sort independently from Roblox game L1', () => {
  const rows = makeCatalog(genreRun, genreCatalog);
  assert.deepEqual(filterAndSort(rows, { collection:'trending-in-strategy', sort:'collection', direction:'asc' }).map(r=>r.id), ['700','14']);
  assert.deepEqual(filterAndSort(rows, { collection:'trending-in-strategy', genre:'Strategy' }).map(r=>r.id), []);
  assert.deepEqual(filterAndSort(rows, { collection:'trending-in-strategy', genre:'Adventure' }).map(r=>r.id), ['700']);
  assert.equal(groupMatch(rows[0], 'trending-in-simulation'), false);
  assert.deepEqual(filterAndSort(rows, { collection:'both' }).map(r=>r.id), ['14']);
});
test('catalog lists unavailable slices even with zero games and no fake positions', () => {
  const sorts = sortDescriptors(genreRun, genreCatalog);
  assert.equal(sorts.length, 4);
  assert.equal(sorts.find(x=>x.sortId==='trending-in-simulation').status,'unavailable');
  assert.equal(sorts.find(x=>x.sortId==='trending-in-simulation').gamesCount,0);
  assert.equal(makeCatalog(genreRun, genreCatalog).some(row => 'trending-in-simulation' in row.membership), false);
});
test('metadata conflicts do not overwrite the preferred first source', () => {
  const altered = structuredClone(genreRun);
  altered.charts[2].games[1].genre = 'Roleplay & Avatar Sim';
  const rows = makeCatalog(altered, genreCatalog);
  const alpha = rows.find(r=>r.id==='14');
  assert.equal(alpha.genre,'Survival');
  assert.equal(alpha.genreConflict,true);
  assert.equal(alpha.membership['trending-in-strategy'].position,12);
});
test('genres work without a loaded catalog and legacy source is preserved', () => {
  const rows = makeCatalog(genreRun);
  assert.equal(genreMemberships(rows.find(r => r.id === '700')).length, 1);
  assert.equal(sortDescriptors(run).length, 2);
  assert.equal(makeCatalog(run).length,3);
});
