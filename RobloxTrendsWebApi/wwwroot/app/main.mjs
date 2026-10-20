import { makeCatalog, catalogStats, filterAndSort, rank, genreMemberships, sortDescriptors, compareCatalogs, TOP, UP } from './data.mjs';

const $ = id => document.getElementById(id);
const fmt = n => n == null ? '—' : Number(n).toLocaleString('ru-RU');
const clock = value => value ? new Date(value).toLocaleString('ru-RU', {day:'2-digit',month:'2-digit',year:'numeric',hour:'2-digit',minute:'2-digit'}) : '—';
const el = (tag, text, cls) => { const n = document.createElement(tag); if (text != null) n.textContent = String(text); if (cls) n.className = cls; return n; };
const app = { catalog: null, runs: [], runId: null, run: null, rows: [], rowsPage: 1, rowsPerPage: 25, jobId: null, pollTimer: null, pollingGeneration: 0, runRequest: 0, historyPage: 1, historyTotal: 0, pageSize: 25, cache: new Map(), lastFocus: null };

async function api(path, opts = {}) {
  const response = await fetch(path, { cache: 'no-store', ...opts });
  if (!response.ok) {
    let problem;
    try { problem = await response.json(); } catch { /* no body */ }
    throw new Error(`${response.status}: ${problem?.detail || problem?.title || response.statusText}`);
  }
  return response.json();
}
function banner(message, variant = '') { const box = $('job-status'); box.textContent = message; box.className = 'job-status ' + variant; box.hidden = false; }
function setView(view) {
  if (!['games', 'history'].includes(view)) view = 'games';
  for (const name of ['games','history']) $('view-' + name).hidden = view !== name;
  for (const btn of document.querySelectorAll('[data-view]')) {
    btn.classList.toggle('active', btn.dataset.view === view);
    if (btn.dataset.view === view) btn.setAttribute('aria-current', 'page'); else btn.removeAttribute('aria-current');
  }
  $('breadcrumb').textContent = view === 'games' ? 'Каталог игр' : 'История сборов';
  if (location.hash !== '#' + view) history.replaceState(null, '', '#' + view);
}
async function refreshHealth() {
  try {
    const data = await api('/health/ready');
    if (data.status !== 'ready') throw new Error('База не готова');
    $('side-dot').classList.add('ready'); $('side-health').textContent = 'PostgreSQL подключена';
  } catch (error) { $('side-dot').classList.remove('ready'); $('side-health').textContent = 'Ошибка подключения БД'; banner(error.message, 'error'); }
}
function option(value, label) { const result = el('option', label); result.value = value; return result; }
function runKind(run) { return run?.planVersion === 2 ? '16 подборок' : run ? '2 топа' : null; }
async function refreshCatalog() {
  try {
    app.catalog = await api('/api/v1/roblox/discovery/catalog');
    $('discovery-mode').querySelector('option[value="genres"]').disabled = false;
    if (app.run) {
      app.rows = makeCatalog(app.run, app.catalog);
      fillCollections(); fillGenres(); drawMetrics(); drawCoverage(); drawRows();
    }
  } catch (error) {
    app.catalog = null;
    $('discovery-mode').value = 'general';
    $('discovery-mode').querySelector('option[value="genres"]').disabled = true;
    banner('Каталог жанров недоступен: ' + error.message + '. Базовый сбор доступен.', 'error');
  }
}
function fillCollections() {
  const select = $('collection'), previous = select.value;
  const choices = sortDescriptors(app.run, app.catalog);
  select.replaceChildren(option('all', 'Все подборки'), option('both', 'В обоих общих топах'));
  for (const item of choices) select.append(option(item.sortId, item.displayName));
  select.value = [...select.options].some(item => item.value === previous) ? previous : 'all';
  // An isolated genre-only run may contain no top-list entries; do not hide missing sources.
  $('sort').querySelector('option[value="collection-asc"]').disabled = ['all', 'both'].includes(select.value);
  if ($('sort').value === 'collection-asc' && ['all', 'both'].includes(select.value)) $('sort').value = 'ccu-desc';
}
function drawCoverage() {
  const list = $('coverage-list'); list.replaceChildren();
  const sorts = sortDescriptors(app.run, app.catalog);
  const present = new Set(sorts.map(sort => sort.sortId));
  if (app.run?.planVersion === 2) {
    for (const expected of app.catalog?.sorts ?? []) {
      if (!present.has(expected.sortId)) sorts.push({ ...expected, status: 'missing', coverage: 'no_run_slice', gamesCount: 0, reasonCode: 'missing_in_saved_run' });
    }
  }
  const unavailable = sorts.filter(sort => sort.status !== 'available');
  $('coverage-summary').textContent = app.run ? `${sorts.length} подборок · ${unavailable.length} с ограничениями/ошибками` : 'Выберите снимок';
  for (const sort of sorts) {
    const item = el('div', null, 'coverage-item'), status = el('span', sort.status === 'available' ? 'Получена' : sort.status === 'missing' ? 'Отсутствует' : sort.status || 'Нет статуса', 'coverage-status ' + (sort.status === 'available' ? 'ready' : 'warning'));
    item.append(el('strong',sort.displayName || sort.sortId), status);
    item.append(el('small', `${fmt(sort.gamesCount)} игр · ${sort.coverage || 'покрытие неизвестно'}${sort.reasonCode ? ' · ' + sort.reasonCode : ''}`));
    list.append(item);
  }
  if (!sorts.length) list.append(el('p', 'Нет данных о подборках в выбранном снимке.', 'detail-hint'));
  const missing = (app.catalog?.genres || []).filter(genre => !genre.sortId);
  const audit = app.run?.catalogAudit;
  const auditNote = $('catalog-audit');
  auditNote.hidden = !audit || audit.status === 'complete';
  auditNote.textContent = audit && audit.status !== 'complete' ? `Проверка каталога Explore неполная: ${audit.reasonCode || audit.status}. Подборки этого run сохраняются со своим собственным покрытием.` : '';
  const footnote = $('missing-genres');
  footnote.hidden = !missing.length || app.run?.planVersion !== 2;
  footnote.textContent = missing.length ? `В наблюдавшемся каталоге Roblox нет отдельных подборок для: ${missing.map(item => item.name).join(', ')}. Это не означает, что в этих жанрах нет игр.` : '';
}
function fillRunOptions() {
  const runSelect = $('run-select'), newer = $('compare-new'), older = $('compare-old');
  const stored = [runSelect.value, newer.value, older.value];
  for (const select of [runSelect,newer,older]) select.replaceChildren(option('', app.runs.length ? 'Выберите запуск' : 'Нет сохранённых запусков'));
  for (const run of app.runs) {
    const title = `${clock(run.completedAtUtc)} · ${runKind(app.cache.get(run.id)) || 'Discovery'} · ${run.status} · ${run.uniqueGameCount} игр`;
    for (const select of [runSelect,newer,older]) select.append(option(run.id, title));
  }
  [runSelect,newer,older].forEach((select,i) => { if (app.runs.some(r => r.id === stored[i])) select.value = stored[i]; });
  if (app.runId && app.runs.some(r => r.id === app.runId)) runSelect.value = app.runId;
  if (!newer.value && app.runs.length) newer.value = app.runs[0].id;
  if (!older.value && app.runs.length > 1) older.value = app.runs[1].id;
}
async function refreshRuns({ selectLatest = false } = {}) {
  const page = await api('/api/v1/roblox/discovery/runs?page=1&pageSize=100');
  app.runs = page.items || [];
  fillRunOptions();
  if (selectLatest && app.runs.length) await selectRun(app.runs[0].id);
  else if (!app.runId && app.runs.length) await selectRun(app.runs[0].id);
  else if (!app.runs.length) drawEmpty();
  await refreshHistory();
}
async function getRun(id) {
  if (app.cache.has(id)) return app.cache.get(id);
  const data = await api('/api/v1/roblox/discovery/runs/' + encodeURIComponent(id));
  app.cache.set(id, data);
  return data;
}
async function selectRun(id) {
  if (!id) return;
  const request = ++app.runRequest;
  $('run-select').value = id;
  try {
    const run = await getRun(id);
    if (request !== app.runRequest) return;
    app.runId = id; app.run = run;
    app.rows = makeCatalog(run, app.catalog);
    app.rowsPage = 1;
    fillRunOptions(); fillCollections(); fillGenres(); drawMetrics(); drawCoverage(); drawRows();
  } catch(error) { if (request === app.runRequest) banner(`Не удалось открыть сохранённый run: ${error.message}`, 'error'); }
}
function drawEmpty() {
  app.run = null; app.runId = null; app.rows = [];
  for (const key of ['unique','top','up','both','genre']) $('metric-' + key).textContent = '—';
  $('run-status').textContent = 'Нет данных'; $('run-date').textContent = '—';
  fillCollections(); drawCoverage();
  $('game-rows').replaceChildren(); addEmptyRow('Сохранённых запусков пока нет. Нажмите «Запустить discovery».');
}
function drawMetrics() {
  const stats = catalogStats(app.rows);
  for (const key of Object.keys(stats)) $('metric-' + key).textContent = fmt(stats[key]);
  const run = app.run;
  $('run-status').textContent = run.status || '—';
  $('run-status').className = 'state-chip ' + (run.status === 'completed' ? 'ready' : 'warning');
  $('run-date').textContent = `Собрано ${clock(run.completedAtUtc)} · ${runKind(run)} · ${run.country || 'all'} / ${run.device || 'all'}`;
}
function fillGenres() {
  const select = $('genre'), prev = select.value, genres = [...new Set(app.rows.map(r => r.genre).filter(Boolean))].sort((a,b) => a.localeCompare(b,'ru'));
  select.replaceChildren(option('all','Все жанры'));
  for (const genre of genres) select.append(option(genre,genre));
  select.value = genres.includes(prev) ? prev : 'all';
}
function addEmptyRow(message) { const tr = el('tr'), td = el('td',message,'empty'); td.colSpan = 7; tr.append(td); $('game-rows').append(tr); }
function formatRank(row, source) { const position = rank(row,source); return position == null ? '—' : '#' + position; }
function drawRows() {
  const [sort,direction] = $('sort').value.split('-');
  const visible = filterAndSort(app.rows, { query:$('search').value, collection:$('collection').value, genre:$('genre').value, sort,direction });
  const pages = Math.max(1, Math.ceil(visible.length / app.rowsPerPage));
  app.rowsPage = Math.min(app.rowsPage, pages);
  const start = (app.rowsPage - 1) * app.rowsPerPage;
  const holder = $('game-rows'); holder.replaceChildren();
  if (visible.length === 0) addEmptyRow(app.rows.length ? 'По выбранным фильтрам игр не найдено.' : 'Нет данных для отображения.');
  for (const row of visible.slice(start,start+app.rowsPerPage)) {
    const tr = el('tr'), nameCell = el('td'), name = el('button', row.name, 'game-title'), id = el('span',row.id,'game-id');
    name.type = 'button'; name.addEventListener('click', () => openGame(row)); nameCell.append(name,id);
    const genre = el('td'); genre.append(el('span',row.genre || 'Не указан','genre-pill'));
    const ccu = el('td',fmt(row.ccu),'ccu');
    const top = el('td'); if (rank(row,TOP) != null) top.append(el('span',formatRank(row,TOP),'rank-pill')); else top.textContent = '—';
    const up = el('td'); if (rank(row,UP) != null) up.append(el('span',formatRank(row,UP),'rank-pill')); else up.textContent = '—';
    const memberships = genreMemberships(row);
    const genreLists = el('td'), pills = el('div',null,'membership-pills');
    for (const [id, membership] of memberships.slice(0, 2)) {
      pills.append(el('span',`${membership.sortGenre || membership.displayName || id} #${membership.position}`,'genre-source-pill'));
    }
    if (memberships.length > 2) pills.append(el('span', `+${memberships.length - 2}`, 'genre-source-more'));
    genreLists.append(memberships.length ? pills : el('span','—'));
    const final = el('td'), open = el('button','›','row-open'); open.type='button'; open.setAttribute('aria-label', `Подробнее: ${row.name}`); open.addEventListener('click', () => openGame(row)); final.append(open);
    tr.append(nameCell,genre,ccu,top,up,genreLists,final); holder.append(tr);
  }
  $('result-caption').textContent = app.run ? `Срез ${clock(app.run.completedAtUtc)} · ${runKind(app.run)} · ${app.run.sourceId || 'Roblox'}` : 'Выберите сохранённый запуск';
  $('table-count').textContent = `Показано ${visible.length ? start + 1 : 0}–${Math.min(start + app.rowsPerPage, visible.length)} из ${fmt(visible.length)} · всего ${fmt(app.rows.length)} игр`;
  $('page-info').textContent = `${app.rowsPage} / ${pages}`;
  $('prev-page').disabled = app.rowsPage <= 1;
  $('next-page').disabled = app.rowsPage >= pages;
}
function openGame(row) {
  app.lastFocus = document.activeElement;
  $('drawer-title').textContent = row.name;
  $('drawer-id').textContent = row.id;
  const body = $('drawer-body'); body.replaceChildren();
  const section = (header) => { const node = el('section',null,'drawer-section'); node.append(el('h3',header)); body.append(node); return node; };
  const addDetail = (holder,label,value) => { const box=el('div'); box.append(el('span',label),el('strong',value)); holder.append(box); };
  const info = section('Данные выбранного снимка'), grid=el('div',null,'detail-grid');
  addDetail(grid,'CCU в Explore',fmt(row.ccu)); addDetail(grid,'Жанр игры (L1)',row.genre || '—');
  addDetail(grid,'Поджанр игры (L2)',row.genreL2 || '—'); addDetail(grid,'Конфликт метаданных',row.genreConflict ? 'Да' : 'Нет');
  addDetail(grid,'Top Trending',formatRank(row,TOP)); addDetail(grid,'Up-and-Coming',formatRank(row,UP));
  addDetail(grid,'Root Place ID',row.rootPlaceId ?? '—');
  if (row.upVotes != null) addDetail(grid,'UpVotes',fmt(row.upVotes));
  info.append(grid,el('p',`Источник: ${clock(row.fetchedAtUtc || app.run?.completedAtUtc)}. Значение CCU не обновляется в реальном времени.`,'detail-hint'));
  const status=section('Вхождение в подборки');
  for (const chart of app.run?.charts || []) {
    if (!row.membership[chart.sortId]) continue;
    status.append(el('p',`${chart.displayName || chart.sortId}: #${row.membership[chart.sortId].position} · ${chart.status} · ${chart.coverage || 'покрытие неизвестно'}${chart.sortGenre ? ' · Подборка жанра ' + chart.sortGenre : ''}`,'detail-hint'));
  }
  status.append(el('p','Жанр игры определяется метаданными Roblox, а не названием подборки. Неизвестное покрытие и ограниченная выдача не подтверждают отсутствие игры в других запусках.','detail-hint'));
  const link = $('game-link');
  if (row.rootPlaceId != null && /^\d+$/.test(String(row.rootPlaceId))) {
    link.href = 'https://www.roblox.com/games/' + encodeURIComponent(String(row.rootPlaceId));
    link.hidden = false;
  } else {
    // Universe ID is not a place ID; do not fabricate an invalid /games/ link.
    link.hidden = true;
  }
  $('drawer-overlay').hidden = false; $('game-drawer').hidden = false;
  document.body.classList.add('drawer-open'); $('close-drawer').focus();
}
function closeGame() {
  $('drawer-overlay').hidden=true; $('game-drawer').hidden=true; document.body.classList.remove('drawer-open');
  if (app.lastFocus?.isConnected) app.lastFocus.focus();
}
async function refreshHistory() {
  const page = app.historyPage;
  let data;
  try { data = await api(`/api/v1/roblox/discovery/runs?page=${page}&pageSize=${app.pageSize}`); }
  catch(error) { $('history-list').replaceChildren(el('div','Не удалось прочитать историю: '+error.message,'empty-comparison')); return; }
  const holder = $('history-list'); holder.replaceChildren();
  const items = data.items || [];
  if (!items.length) holder.append(el('div', 'На этой странице нет сохранённых запусков.','empty-comparison'));
  for (const item of items) {
    const entry = el('div',null,'history-entry'), left=el('div');
    left.append(el('b', `${clock(item.completedAtUtc)} · ${runKind(app.cache.get(item.id)) || 'Discovery'} · ${item.status} · ${fmt(item.uniqueGameCount)} игр`),el('small',`Run: ${item.id} · Хранится до ${clock(item.expiresAtUtc)}`));
    const btn=el('button','Открыть →','secondary-btn'); btn.addEventListener('click',async()=>{setView('games'); await selectRun(item.id);});
    entry.append(left,btn); holder.append(entry);
  }
  const total = typeof data.totalCount === 'number' ? data.totalCount : null;
  app.historyTotal = total;
  $('history-page').textContent = `Страница ${app.historyPage}` + (total != null ? ` · ${fmt(total)} записей` : '');
  $('history-prev').disabled=page===1;
  $('history-next').disabled=total != null ? page*app.pageSize >= total : items.length < app.pageSize;
}
async function compareRuns() {
  const newerId = $('compare-new').value, olderId = $('compare-old').value, box = $('comparison');
  if (!newerId || !olderId) { box.replaceChildren(el('div','Выберите два запуска.','empty-comparison')); return; }
  if (newerId === olderId) { box.replaceChildren(el('div','Выберите два разных запуска.','empty-comparison')); return; }
  const newerSummary = app.runs.find(r=>r.id===newerId), olderSummary=app.runs.find(r=>r.id===olderId);
  if (newerSummary && olderSummary && new Date(newerSummary.completedAtUtc)<new Date(olderSummary.completedAtUtc)) {
    box.replaceChildren(el('div','Сначала выберите более новый запуск, затем более старый.','empty-comparison')); return;
  }
  $('compare-btn').disabled=true;
  box.replaceChildren(el('div','Сравнение снимков…','empty-comparison'));
  try {
    const [a,b] = await Promise.all([getRun(newerId),getRun(olderId)]);
    const comparison=compareCatalogs(makeCatalog(a, app.catalog),makeCatalog(b, app.catalog));
    box.replaceChildren(); const cards=el('div',null,'compare-cards');
    for (const [count,label] of [[comparison.onlyCurrent.length,'Только в новой выдаче'],[comparison.shared.length,'Есть в обеих'],[comparison.onlyPrevious.length,'Только в старой выдаче']]) {
      const card=el('div',null,'compare-card'); card.append(el('b',fmt(count)),el('span',label)); cards.append(card);
    }
    box.append(cards);
    const names=(rows)=>rows.slice(0,10).map(r=>r.name).join(' · ') || 'Нет';
    box.append(el('p',`Только в новом снимке (до 10): ${names(comparison.onlyCurrent)}`,'compare-list'));
    box.append(el('p',`Только в старом снимке (до 10): ${names(comparison.onlyPrevious)}`,'compare-list'));
    box.append(el('p','Сравниваются уникальные Universe ID из всех подборок каждого запуска. Различия ограниченных выдач не доказывают появление или исчезновение игры в Roblox.','detail-hint'));
  } catch(error) { box.replaceChildren(el('div','Ошибка сравнения: '+error.message,'empty-comparison')); }
  finally { $('compare-btn').disabled=false; }
}
function stopPolling() { clearTimeout(app.pollTimer); app.pollTimer=null; ++app.pollingGeneration; }
async function pollJob(id, generation, failures=0) {
  if (generation !== app.pollingGeneration) return;
  try {
    const status = await api('/api/v1/roblox/discovery/jobs/'+encodeURIComponent(id));
    if (generation !== app.pollingGeneration) return;
    if (status.status === 'completed') {
      app.jobId=null; $('start-job').disabled=false; $('discovery-mode').disabled=false;
      banner('Сбор завершён. Результат сохранён в PostgreSQL. Обновляю каталог…','success');
      try {
        await refreshRuns();
        if (status.runId) await selectRun(status.runId);
      } catch (error) {
        banner('Сбор сохранён, но обновить каталог не удалось: '+error.message,'error');
      }
      return;
    }
    if (status.status === 'failed') {
      app.jobId=null; $('start-job').disabled=false; $('discovery-mode').disabled=false;
      banner(`Ошибка задания: ${status.errorCode || 'неизвестная ошибка'}`,'error'); return;
    }
    banner(`Задание ${status.status}. Ожидание collection worker…`);
    failures=0;
  } catch(error) {
    if (generation !== app.pollingGeneration) return;
    banner('Нет ответа о статусе задания: '+error.message+' · Повторяю запрос…','error');
    failures++;
  }
  const delay = Math.min(12000,1800*Math.max(1,failures));
  app.pollTimer=setTimeout(()=>pollJob(id,generation,failures),delay);
}
async function startDiscovery() {
  if (app.jobId) return;
  const genreMode = $('discovery-mode').value === 'genres';
  $('start-job').disabled=true; $('discovery-mode').disabled=true;
  banner(`Создаю ${genreMode ? 'жанровое' : 'базовое'} задание в PostgreSQL…`);
  try {
    const accepted = await api(genreMode ? '/api/v1/roblox/discovery/jobs/genres' : '/api/v1/roblox/discovery/jobs',{method:'POST'});
    app.jobId=accepted.jobId;
    stopPolling(); await pollJob(app.jobId,app.pollingGeneration);
  } catch(error) { app.jobId=null; $('start-job').disabled=false; $('discovery-mode').disabled=false; banner('Не удалось запустить discovery: '+error.message,'error'); }
}
function bind() {
  for (const button of document.querySelectorAll('[data-view]')) button.addEventListener('click',()=>setView(button.dataset.view));
  $('run-select').addEventListener('change', e=>selectRun(e.target.value));
  $('start-job').addEventListener('click',startDiscovery);
  for (const id of ['search','collection','genre','sort']) $(id).addEventListener(id==='search'?'input':'change',()=>{ if(id==='collection') fillCollections(); app.rowsPage=1;drawRows();});
  $('prev-page').addEventListener('click',()=>{app.rowsPage--;drawRows();});
  $('next-page').addEventListener('click',()=>{app.rowsPage++;drawRows();});
  $('refresh').addEventListener('click',()=>Promise.allSettled([refreshHealth(),refreshCatalog(),refreshRuns()]).then(results=>{if(results[2].status==='rejected')banner('Ошибка обновления: '+results[2].reason.message,'error');}));
  $('history-refresh').addEventListener('click',()=>refreshRuns().catch(error=>banner(error.message,'error')));
  $('history-prev').addEventListener('click',()=>{app.historyPage--;refreshHistory();});
  $('history-next').addEventListener('click',()=>{app.historyPage++;refreshHistory();});
  $('compare-btn').addEventListener('click',compareRuns);
  $('drawer-overlay').addEventListener('click',closeGame);
  $('close-drawer').addEventListener('click',closeGame);
  document.addEventListener('keydown',event=>{if(event.key==='Escape' && !$('game-drawer').hidden)closeGame();});
  window.addEventListener('pagehide',stopPolling);
  window.addEventListener('hashchange',()=>setView(location.hash.replace('#','')));
}
bind(); setView(location.hash.replace('#',''));
Promise.allSettled([refreshHealth(),refreshCatalog(),refreshRuns()]).then(results=>{
  if(results[2].status==='rejected'){
    banner('Не удалось загрузить каталог запусков: '+results[2].reason.message,'error');
    $('game-rows').replaceChildren(); addEmptyRow('Ошибка загрузки: проверьте API и PostgreSQL.');
  }
});
