// Pure data transformations for the local discovery dashboard.
// A discovery snapshot is NOT a measurement timeline; ranks/CCU refer to the fetch time.
export const TOP = 'top-trending';
export const UP = 'up-and-coming';

export function makeCatalog(run) {
  const games = new Map();
  for (const chart of run?.charts ?? []) {
    for (const game of chart.games ?? []) {
      const id = String(game.universeId);
      if (!/^\d+$/.test(id)) continue;
      let row = games.get(id);
      if (!row) {
        row = {
          id, name: game.name || `Universe ${id}`,
          rootPlaceId: game.rootPlaceId ?? null,
          genre: game.genre || '',
          ccu: game.playerCount ?? null,
          upVotes: game.upVotes ?? null,
          downVotes: game.downVotes ?? null,
          membership: {}, fetchedAtUtc: chart.fetchedAtUtc ?? null,
        };
        games.set(id, row);
      } else {
        // Prefer present data; do not replace a numeric zero with null.
        if (!row.genre && game.genre) row.genre = game.genre;
        if (row.ccu == null && game.playerCount != null) row.ccu = game.playerCount;
        if (row.rootPlaceId == null) row.rootPlaceId = game.rootPlaceId ?? null;
        if (row.upVotes == null) row.upVotes = game.upVotes ?? null;
        if (row.downVotes == null) row.downVotes = game.downVotes ?? null;
      }
      const old = row.membership[chart.sortId];
      if (!old || game.position < old.position) {
        row.membership[chart.sortId] = {
          position: game.position,
          fetchedAtUtc: chart.fetchedAtUtc ?? null,
          coverage: chart.coverage,
          status: chart.status,
        };
      }
    }
  }
  return [...games.values()];
}

export function rank(row, sortId) { return row.membership[sortId]?.position ?? null; }
export function groupMatch(row, filter) {
  const top = rank(row, TOP) != null;
  const up = rank(row, UP) != null;
  return filter === 'both' ? top && up : filter === TOP ? top : filter === UP ? up : true;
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
