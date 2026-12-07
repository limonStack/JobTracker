// План обучения: курсы, книги, темы — по очереди. Текущий шаг — первый непройденный; «Готово» отмечает его
// и показывает следующий. Порядок — дробное поле order: перемещение меняет только сам шаг (одна правка в очереди).
// Данные — в снимке sync.state.plan, каждая правка уходит PUT /api/plan/{id} целиком (идемпотентно, работает офлайн).

const today = () => { const d = new Date(); return `${d.getFullYear()}-${String(d.getMonth() + 1).padStart(2, '0')}-${String(d.getDate()).padStart(2, '0')}`; };
const byOrder = (a, b) => a.order - b.order || a.id.localeCompare(b.id);

/** Очередь и пройденное; current — шаг, который проходится сейчас. */
export function planView(steps) {
  const sorted = [...steps].sort(byOrder);
  const todo = sorted.filter(s => !s.doneOn);
  const done = sorted.filter(s => s.doneOn);
  return { todo, done, current: todo[0] ?? null };
}

/** Место нового шага — в конце очереди. */
export const orderLast = steps => steps.length ? Math.max(...steps.map(s => s.order)) + 1 : 1;

/**
 * Новое значение order для шага при перемещении среди непройденных: 'top' — сделать текущим,
 * 'up' / 'down' — на одно место. null — двигать некуда.
 */
export function moveOrder(steps, id, where) {
  const { todo } = planView(steps);
  const i = todo.findIndex(s => s.id === id);
  if (i < 0) return null;
  const at = k => todo[k]?.order;
  if (where === 'top') return i === 0 ? null : at(0) - 1;
  if (where === 'up') return i === 0 ? null : i === 1 ? at(0) - 1 : (at(i - 2) + at(i - 1)) / 2;
  if (where === 'down') return i === todo.length - 1 ? null : i === todo.length - 2 ? at(i + 1) + 1 : (at(i + 1) + at(i + 2)) / 2;
  return null;
}

/** Тело PUT /api/plan/{id} — состояние шага целиком. */
export const stepBody = s => ({ title: s.title, note: s.note, order: s.order, doneOn: s.doneOn ?? null, createdOn: s.createdOn });

const esc = s => String(s).replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;');
const escAttr = s => esc(s).replace(/"/g, '&quot;');
const fmtDate = key => key ? key.split('-').reverse().join('.') : '';
// ссылки кликабельны (новая вкладка, шаг не раскрывают)
const linkify = s => esc(s).replace(/https?:\/\/[^\s<]+/g, u => `<a href="${u.replace(/"/g, '&quot;')}" target="_blank" rel="noopener" data-act="link">${u}</a>`);

export function startPlan(sync, newId) {
  const panel = document.getElementById('plan');
  const btn = document.getElementById('plan-toggle');
  const steps = () => (sync.state.plan ??= []);       // снимок из браузера до обновления сервера — без плана
  const opened = new Set();                           // раскрытые шаги
  let doneOpen = false;                               // «Пройдено» развёрнуто

  const save = (s, label) => sync.enqueue('PUT', `/api/plan/${s.id}`, stepBody(s), label);

  function add(title, note = '') {
    const s = { id: newId(), title, note, order: orderLast(steps()), createdOn: today(), doneOn: null };
    steps().push(s);
    save(s, `план: «${title}»`);
    return s;
  }

  function updateButton() {
    const { current, todo, done } = planView(steps());
    btn.title = current ? `План обучения — сейчас: ${current.title} (осталось ${todo.length})`
      : done.length ? 'План обучения пройден — добавьте следующий шаг' : 'План обучения: курсы, книги, темы по очереди';
  }

  function stepRow(s, n, isCurrent) {
    const open = opened.has(s.id);
    return `<li class="plan-step${isCurrent ? ' current' : ''}" data-step="${s.id}">` +
      `<div class="plan-row" data-act="toggle">` +
        `<span class="plan-num">${n}</span>` +
        `<span class="idea-title" title="${escAttr(s.title)}">${linkify(s.title)}</span>` +
        `<span class="plan-moves">` +
          (n > 1 ? `<button type="button" class="plan-move" data-act="top" title="Сделать текущим — начать сейчас" aria-label="Сделать текущим">⤒</button>` +
                   `<button type="button" class="plan-move" data-act="up" title="Выше" aria-label="Выше">↑</button>` : '') +
          `<button type="button" class="plan-move" data-act="down" title="Ниже" aria-label="Ниже">↓</button>` +
        `</span>` +
        `<span class="job-arrow">${open ? '▾' : '▸'}</span>` +
      `</div>` +
      (open ? detail(s) : s.note ? `<div class="idea-text">${linkify(s.note.length > 160 ? s.note.slice(0, 160) + '…' : s.note)}</div>` : '') +
    `</li>`;
  }

  const detail = s => `<div class="idea-detail">` +
    `<label class="job-field">Шаг<input data-act="title" value="${escAttr(s.title)}"></label>` +
    `<label class="job-field">Подробнее<textarea data-act="note" rows="3" placeholder="Ссылка на курс, главы, что сделать на практике">${esc(s.note)}</textarea></label>` +
    `<span class="job-empty">Добавлен ${fmtDate(s.createdOn)}${s.doneOn ? ` · пройден ${fmtDate(s.doneOn)}` : ''}</span>` +
    `<button type="button" class="jobs-btn danger" data-act="del">Удалить шаг</button>` +
  `</div>`;

  function render() {
    updateButton();
    if (panel.hidden) return;
    const all = steps();
    const { todo, done, current } = planView(all);
    const pct = all.length ? Math.round(done.length / all.length * 100) : 0;
    const next = todo[1];

    const now = current
      ? `<div class="plan-now" data-step="${current.id}">` +
          `<div class="plan-now-label">Сейчас · шаг ${done.length + 1} из ${all.length}</div>` +
          `<div class="plan-now-title">${linkify(current.title)}</div>` +
          (current.note ? `<div class="plan-now-note">${linkify(current.note)}</div>` : '') +
          `<div class="plan-now-actions"><button type="button" class="jobs-btn primary" data-act="done">✓ Готово — к следующему</button>` +
            (next ? `<span class="plan-next">дальше: ${esc(next.title)}</span>` : `<span class="plan-next">это последний шаг</span>`) + `</div>` +
        `</div>`
      : all.length ? `<div class="plan-now plan-finished">🎉 План пройден — добавьте, что изучать дальше</div>` : '';

    panel.innerHTML =
      `<div class="jobs-head"><span class="jobs-title">🧭 План обучения</span>` +
        (all.length ? `<span class="plan-count">${done.length} из ${all.length}</span>` : '') +
        `<button type="button" class="cal-close" data-act="close" title="Закрыть" aria-label="Закрыть">✕</button></div>` +
      (all.length ? `<div class="plan-bar"><span style="width:${pct}%"></span></div>` : '') +
      now +
      `<form class="idea-add"><input name="t" placeholder="Следующий шаг — Enter, чтобы добавить в конец очереди" required autocomplete="off">` +
        `<button type="submit" class="jobs-btn primary">Добавить</button></form>` +
      (todo.length
        ? `<ol class="plan-list">${todo.map((s, i) => stepRow(s, i + 1, i === 0)).join('')}</ol>`
        : all.length ? '' : `<div class="job-empty">План пуст. Запишите курсы, книги и темы в том порядке, в каком будете их проходить, — здесь всегда будет видно, что сейчас и что дальше. Пункты можно перенести и из заметок 📝 кнопкой «В план».</div>`) +
      (done.length
        ? `<details class="plan-done"${doneOpen ? ' open' : ''}><summary>Пройдено · ${done.length}</summary><ul class="plan-list">` +
            [...done].sort((a, b) => b.doneOn.localeCompare(a.doneOn)).map(s =>
              `<li class="plan-step done" data-step="${s.id}"><div class="plan-row" data-act="toggle">` +
                `<span class="plan-num">✓</span><span class="idea-title" title="${escAttr(s.title)}">${linkify(s.title)}</span>` +
                `<span class="plan-date">${fmtDate(s.doneOn)}</span>` +
                `<button type="button" class="plan-move" data-act="undo" title="Вернуть в очередь" aria-label="Вернуть в очередь">↺</button>` +
                `<span class="job-arrow">${opened.has(s.id) ? '▾' : '▸'}</span>` +
              `</div>${opened.has(s.id) ? detail(s) : ''}</li>`).join('') +
          `</ul></details>`
        : '');
  }

  function setOpen(open) {
    if (open) document.dispatchEvent(new CustomEvent('panel-open', { detail: 'plan' }));
    panel.hidden = !open;
    btn.setAttribute('aria-pressed', open);
    render();
    if (open) panel.querySelector('.idea-add input').focus();
  }

  btn.addEventListener('click', () => setOpen(panel.hidden));
  // панели стоят на одном месте — открылась другая, эта закрывается
  document.addEventListener('panel-open', e => { if (e.detail !== 'plan' && !panel.hidden) setOpen(false); });
  // перенос из заметок: шаг встаёт в конец очереди, кнопка плана коротко подсвечивается
  document.addEventListener('plan-add', e => {
    add(e.detail.title, e.detail.note || '');
    render();
    btn.classList.remove('flash'); void btn.offsetWidth; btn.classList.add('flash');
  });

  panel.addEventListener('click', e => {
    const t = e.target.closest('[data-act]');
    if (!t) return;
    const s = steps().find(x => x.id === t.closest('[data-step]')?.dataset.step);
    switch (t.dataset.act) {
      case 'close': setOpen(false); return;
      case 'link': return;                            // ссылку открывает браузер
      case 'toggle': if (s) { if (opened.has(s.id)) opened.delete(s.id); else opened.add(s.id); } break;
      case 'done': if (s) { s.doneOn = today(); opened.delete(s.id); save(s, `пройдено: «${s.title}»`); } break;
      case 'undo': if (s) { s.doneOn = null; save(s, `снова в плане: «${s.title}»`); } break;
      case 'top': case 'up': case 'down': {
        const order = s && moveOrder(steps(), s.id, t.dataset.act);
        if (order === null || order === undefined) return;
        s.order = order;
        save(s, `порядок плана: «${s.title}»`);
        break;
      }
      case 'del':
        if (!s || !confirm(`Удалить шаг «${s.title}»?`)) return;
        sync.state.plan = steps().filter(x => x !== s);
        sync.enqueue('DELETE', `/api/plan/${s.id}`, undefined, 'удалить шаг плана');
        break;
      default: return;
    }
    render();
  });
  panel.addEventListener('toggle', e => { if (e.target.matches('.plan-done')) doneOpen = e.target.open; }, true);
  panel.addEventListener('change', e => {
    const t = e.target, s = steps().find(x => x.id === t.closest('[data-step]')?.dataset.step);
    if (!s) return;
    if (t.dataset.act === 'title') { const v = t.value.trim(); if (!v) return; s.title = v; }
    else if (t.dataset.act === 'note') s.note = t.value.replace(/\s+$/, '');
    else return;
    save(s, `шаг плана «${s.title}»`);
    render();
  });
  panel.addEventListener('submit', e => {
    e.preventDefault();
    const title = (new FormData(e.target).get('t') || '').toString().trim();
    if (!title) return;
    add(title);
    render();
    panel.querySelector('.idea-add input').focus();
  });
  document.addEventListener('keydown', e => {
    if (e.key === 'Escape' && !panel.hidden && !e.target.closest('#plan input, #plan textarea')) setOpen(false);
  });
  // свежий снимок с сервера (правки с другого устройства); не перерисовываем под курсором ввода
  sync.onReplaced(() => { if (!panel.contains(document.activeElement)) render(); else updateButton(); });

  updateButton();
}
