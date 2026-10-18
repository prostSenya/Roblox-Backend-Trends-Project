import { makeCatalog, catalogStats, filterAndSort, rank, compareCatalogs, TOP, UP } from './data.mjs';

const $ = id => document.getElementById(id);
const fmt = n => n == null ? '—' : Number(n).toLocaleString('ru-RU');
const clock = value => value ? new Date(value).toLocaleString('ru-RU', {day:'2-digit',month:'2-digit',year:'numeric',hour:'2-digit',minute:'2-digit'}) : '—';
const el = (tag, text, cls) => { const n = document.createElement(tag); if (text != null) n.textContent = String(text); if (cls) n.className = cls; return n; };
const app = { runs: [], runId: null, run: null, rows: [], rowsPage: 1, rowsPerPage: 25, jobId: null, pollTimer: null, pollingGeneration: 0, runRequest: 0, historyPage: 1, historyTotal: 0, pageSize: 25, cache: new Map(), lastFocus: null };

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
function fillRunOptions() {
  const runSelect = $('run-select'), newer = $('compare-new'), older = $('compare-old');
  const stored = [runSelect.value, newer.value, older.value];
  for (const select of [runSelect,newer,older]) select.replaceChildren(option('', app.runs.length ? 'Выберите запуск' : 'Нет сохранённых запусков'));
  for (const run of app.runs) {
    const title = `${clock(run.completedAtUtc)} · ${run.status} · ${run.uniqueGameCount} игр`;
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
    app.rows = makeCatalog(run);
    app.rowsPage = 1;
    fillGenres(); drawMetrics(); drawRows();
  } catch(error) { if (request === app.runRequest) banner(`Не удалось открыть сохранённый run: ${error.message}`, 'error'); }
}
function drawEmpty() {
  app.run = null; app.runId = null; app.rows = [];
  for (const key of ['unique','top','up','both']) $('metric-' + key).textContent = '—';
  $('run-status').textContent = 'Нет данных'; $('run-date').textContent = '—';
  $('game-rows').replaceChildren(); addEmptyRow('Сохранённых запусков пока нет. Нажмите «Запустить discovery».');
}
function drawMetrics() {
  const stats = catalogStats(app.rows);
  for (const key of Object.keys(stats)) $('metric-' + key).textContent = fmt(stats[key]);
  const run = app.run;
  $('run-status').textContent = run.status || '—';
  $('run-status').className = 'state-chip ' + (run.status === 'completed' ? 'ready' : 'warning');
  $('run-date').textContent = `Собрано ${clock(run.completedAtUtc)} · ${run.country || 'all'} / ${run.device || 'all'}`;
}
function fillGenres() {
  const select = $('genre'), prev = select.value, genres = [...new Set(app.rows.map(r => r.genre).filter(Boolean))].sort((a,b) => a.localeCompare(b,'ru'));
  select.replaceChildren(option('all','Все жанры'));
  for (const genre of genres) select.append(option(genre,genre));
  select.value = genres.includes(prev) ? prev : 'all';
}
function addEmptyRow(message) { const tr = el('tr'), td = el('td',message,'empty'); td.colSpan = 6; tr.append(td); $('game-rows').append(tr); }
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
    const final = el('td'), open = el('button','›','row-open'); open.type='button'; open.setAttribute('aria-label', `Подробнее: ${row.name}`); open.addEventListener('click', () => openGame(row)); final.append(open);
    tr.append(nameCell,genre,ccu,top,up,final); holder.append(tr);
  }
  $('result-caption').textContent = app.run ? `Срез ${clock(app.run.completedAtUtc)} · ${app.run.sourceId || 'Roblox'}` : 'Выберите сохранённый запуск';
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
  addDetail(grid,'CCU в Charts',fmt(row.ccu)); addDetail(grid,'Жанр',row.genre || '—');
  addDetail(grid,'Top Trending',formatRank(row,TOP)); addDetail(grid,'Up-and-Coming',formatRank(row,UP));
  addDetail(grid,'Root Place ID',row.rootPlaceId ?? '—');
  if (row.upVotes != null) addDetail(grid,'UpVotes',fmt(row.upVotes));
  info.append(grid,el('p',`Источник: ${clock(row.fetchedAtUtc || app.run?.completedAtUtc)}. Значение CCU не обновляется в реальном времени.`,'detail-hint'));
  const status=section('Покрытие источника');
  for (const chart of app.run?.charts || []) {
    if (!row.membership[chart.sortId]) continue;
    status.append(el('p',`${chart.displayName || chart.sortId}: ${chart.status}, ${chart.coverage}, позиция #${row.membership[chart.sortId].position}`,'detail-hint'));
  }
  status.append(el('p','Неизвестное покрытие и ограниченная выдача не подтверждают отсутствие игры в других запусках.','detail-hint'));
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
    left.append(el('b', `${clock(item.completedAtUtc)} · ${item.status} · ${fmt(item.uniqueGameCount)} игр`),el('small',`Run: ${item.id} · Хранится до ${clock(item.expiresAtUtc)}`));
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
    const comparison=compareCatalogs(makeCatalog(a),makeCatalog(b));
    box.replaceChildren(); const cards=el('div',null,'compare-cards');
    for (const [count,label] of [[comparison.onlyCurrent.length,'Только в новой выдаче'],[comparison.shared.length,'Есть в обеих'],[comparison.onlyPrevious.length,'Только в старой выдаче']]) {
      const card=el('div',null,'compare-card'); card.append(el('b',fmt(count)),el('span',label)); cards.append(card);
    }
    box.append(cards);
    const names=(rows)=>rows.slice(0,10).map(r=>r.name).join(' · ') || 'Нет';
    box.append(el('p',`Только в новом снимке (до 10): ${names(comparison.onlyCurrent)}`,'compare-list'));
    box.append(el('p',`Только в старом снимке (до 10): ${names(comparison.onlyPrevious)}`,'compare-list'));
    box.append(el('p','Это различия двух ответов Charts, а не подтверждённые появления или исчезновения в Roblox.','detail-hint'));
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
      app.jobId=null; $('start-job').disabled=false;
      banner('Сбор завершён. Результат сохранён в PostgreSQL. Обновляю каталог…','success');
      await refreshRuns({selectLatest:true});
      if (status.runId) await selectRun(status.runId);
      return;
    }
    if (status.status === 'failed') {
      app.jobId=null; $('start-job').disabled=false;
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
  $('start-job').disabled=true; banner('Создаю задание в PostgreSQL…');
  try {
    const accepted = await api('/api/v1/roblox/discovery/jobs',{method:'POST'});
    app.jobId=accepted.jobId;
    stopPolling(); await pollJob(app.jobId,app.pollingGeneration);
  } catch(error) { app.jobId=null; $('start-job').disabled=false; banner('Не удалось запустить discovery: '+error.message,'error'); }
}
function bind() {
  for (const button of document.querySelectorAll('[data-view]')) button.addEventListener('click',()=>setView(button.dataset.view));
  $('run-select').addEventListener('change', e=>selectRun(e.target.value));
  $('start-job').addEventListener('click',startDiscovery);
  for (const id of ['search','collection','genre','sort']) $(id).addEventListener(id==='search'?'input':'change',()=>{app.rowsPage=1;drawRows();});
  $('prev-page').addEventListener('click',()=>{app.rowsPage--;drawRows();});
  $('next-page').addEventListener('click',()=>{app.rowsPage++;drawRows();});
  $('refresh').addEventListener('click',()=>Promise.allSettled([refreshHealth(),refreshRuns()]).then(results=>{if(results[1].status==='rejected')banner('Ошибка обновления: '+results[1].reason.message,'error');}));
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
Promise.allSettled([refreshHealth(),refreshRuns()]).then(results=>{
  if(results[1].status==='rejected'){
    banner('Не удалось загрузить каталог: '+results[1].reason.message,'error');
    $('game-rows').replaceChildren(); addEmptyRow('Ошибка загрузки: проверьте API и PostgreSQL.');
  }
});
