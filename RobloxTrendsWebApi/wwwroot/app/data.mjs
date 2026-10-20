// Snapshot-only view models. Roblox source-sort membership and game taxonomy are independent.
export const TOP = 'top-trending';
export const UP = 'up-and-coming';
const GENERAL = new Set([TOP, UP]);

export function sortDescriptors(run, catalog) {
  const descriptions = new Map((catalog?.sorts ?? []).map(sort => [sort.sortId, sort]));
  const available = new Map();
  for (const chart of run?.charts ?? []) {
    if (!chart?.sortId || available.has(chart.sortId)) continue;
    const reference = descriptions.get(chart.sortId);
    available.set(chart.sortId, {
      sortId: chart.sortId,
      displayName: chart.displayName || reference?.displayName || chart.sortId,
      kind: chart.kind ?? reference?.kind ?? (GENERAL.has(chart.sortId) ? 'general' : 'unknown'),
      genre: chart.sortGenre ?? reference?.genre ?? null,
      status: chart.status,
      coverage: chart.coverage,
      reasonCode: chart.reasonCode,
      gamesCount: chart.games?.length ?? 0,
    });
  }
  return [...available.values()];
}

export function makeCatalog(run, catalog) {
  const games = new Map();
  const descriptors = new Map((catalog?.sorts ?? []).map(sort => [sort.sortId, sort]));
  for (const chart of run?.charts ?? []) {
    if (!chart?.sortId) continue;
    const sort = descriptors.get(chart.sortId);
    for (const game of chart.games ?? []) {
      const id = String(game.universeId);
      if (!/^\d+$/.test(id)) continue;
      let row = games.get(id);
      if (!row) {
        row = {
          id, name: game.name || `Universe ${id}`,
          rootPlaceId: game.rootPlaceId ?? null,
          genre: game.genre || '', genreL2: game.genreL2 || '', genreConflict: false,
          ccu: game.playerCount ?? null, upVotes: game.upVotes ?? null, downVotes: game.downVotes ?? null,
          membership: {}, fetchedAtUtc: chart.fetchedAtUtc ?? null,
        };
        games.set(id, row);
      } else {
        // First nonempty L1/L2 in immutable chart order; conflicts must remain visible.
        if (row.genre && game.genre && row.genre !== game.genre) row.genreConflict = true;
        if (row.genreL2 && game.genreL2 && row.genreL2 !== game.genreL2) row.genreConflict = true;
        if (!row.genre && game.genre) row.genre = game.genre;
        if (!row.genreL2 && game.genreL2) row.genreL2 = game.genreL2;
        if (row.ccu == null && game.playerCount != null) row.ccu = game.playerCount;
        if (row.rootPlaceId == null) row.rootPlaceId = game.rootPlaceId ?? null;
        if (row.upVotes == null) row.upVotes = game.upVotes ?? null;
        if (row.downVotes == null) row.downVotes = game.downVotes ?? null;
      }
      const old = row.membership[chart.sortId];
      if (!old || game.position < old.position) {
        row.membership[chart.sortId] = {
          position: game.position, fetchedAtUtc: chart.fetchedAtUtc ?? null,
          coverage: chart.coverage, status: chart.status,
          kind: chart.kind ?? sort?.kind ?? (GENERAL.has(chart.sortId) ? 'general' : 'unknown'),
          sortGenre: chart.sortGenre ?? sort?.genre ?? null,
          displayName: chart.displayName || sort?.displayName || chart.sortId,
        };
      }
    }
  }
  return [...games.values()];
}

export function rank(row, sortId) { return row.membership[sortId]?.position ?? null; }
export function genreMemberships(row) { return Object.entries(row.membership).filter(([id, source]) => source.kind === 'genre' || (!GENERAL.has(id) && source.kind !== 'general')); }
export function groupMatch(row, filter) {
  const top = rank(row, TOP) != null;
  const up = rank(row, UP) != null;
  return filter === 'both' ? top && up : filter === 'all' ? true : rank(row, filter) != null;
}

export function filterAndSort(rows, { query = '', collection = 'all', genre = 'all', sort = 'ccu', direction = 'desc' } = {}) {
  const needle = query.trim().toLocaleLowerCase();
  const filtered = rows.filter(row =>
    groupMatch(row, collection) &&
    (genre === 'all' || row.genre === genre) &&
    (!needle || row.name.toLocaleLowerCase().includes(needle) || row.id.includes(needle))
  );
  const get = (row) => {
    if (sort === 'name') return row.name.toLocaleLowerCase();
    if (sort === 'top') return rank(row, TOP);
    if (sort === 'up') return rank(row, UP);
    if (sort === 'collection') return collection === 'all' || collection === 'both' ? null : rank(row, collection);
    return row.ccu;
  };
  filtered.sort((a, b) => {
    const va = get(a); const vb = get(b);
    if (va == null && vb != null) return 1;
    if (vb == null && va != null) return -1;
    if (va != null && vb != null) {
      const result = typeof va === 'string' ? va.localeCompare(vb, 'ru') : va - vb;
      if (result) return direction === 'desc' ? -result : result;
    }
    return a.id.localeCompare(b.id);
  });
  return filtered;
}

export function catalogStats(rows) {
  return {
    unique: rows.length,
    top: rows.filter(row => rank(row, TOP) != null).length,
    up: rows.filter(row => rank(row, UP) != null).length,
    both: rows.filter(row => rank(row, TOP) != null && rank(row, UP) != null).length,
    genre: rows.filter(row => genreMemberships(row).length > 0).length,
  };
}

export function compareCatalogs(current, previous) {
  const currentIds = new Set(current.map(game => game.id));
  const previousIds = new Set(previous.map(game => game.id));
  return {
    onlyCurrent: current.filter(game => !previousIds.has(game.id)),
    onlyPrevious: previous.filter(game => !currentIds.has(game.id)),
    shared: current.filter(game => previousIds.has(game.id)),
  };
}
