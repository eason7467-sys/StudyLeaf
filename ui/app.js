(() => {
 const host = window.chrome && window.chrome.webview;
 const post = (msg) => host && host.postMessage(msg);
 const postWithFiles = (msg, files) => host && host.postMessageWithAdditionalObjects(msg, files);

 let state = null;
 let inboxKind = 'all';
 let inboxQuery = '';
 let pageZoom = Math.max(70, Math.min(220, Number(localStorage.getItem('studyleaf.pageZoom')) || 100));
 let bodyFontSize = Math.max(8, Math.min(24, Number(localStorage.getItem('studyleaf.bodyFontSize')) || 15));
 let headerCollapsed = localStorage.getItem('studyleaf.headerCollapsed') === '1';
 let freshImgIdx = 0;
 let editingCardId = null;
 let editingShowQuiz = false;
 let quizState = {}; // cardId -> { revealed, selected, submitted }
 let lightboxMeta = null;
 let outlineEntries = [];
 let outlineActiveKey = '';
 let outlineScrubbing = false;
 let outlineJumpLockUntil = 0;

 const $ = (id) => document.getElementById(id);

 function esc(s) {
  return String(s == null ? '' : s)
   .replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;')
   .replace(/"/g, '&quot;').replace(/'/g, '&#39;');
 }

 // ===== KaTeX Smart Math Formatter =====
 const GREEK_MAP = {
  'α': '\\alpha', 'β': '\\beta', 'γ': '\\gamma', 'δ': '\\delta', 'ε': '\\varepsilon',
  'θ': '\\theta', 'λ': '\\lambda', 'μ': '\\mu', 'ρ': '\\rho', 'σ': '\\sigma',
  'τ': '\\tau', 'φ': '\\phi', 'ω': '\\omega', 'π': '\\pi', 'Δ': '\\Delta',
  'Ω': '\\Omega', 'Σ': '\\Sigma', '×': '\\times', '·': '\\cdot', '±': '\\pm',
  '≤': '\\le', '≥': '\\ge', '≈': '\\approx', '≠': '\\ne', '→': '\\to', '∞': '\\infty', '−': '-'
 };
 function toTex(raw) {
  let s = String(raw || '').trim();
  for (const [k, v] of Object.entries(GREEK_MAP)) s = s.split(k).join(' ' + v + ' ');
  return s;
 }
 function looksLikeFormulaLine(line) {
  const t = (line || '').trim();
  if (t.length < 3 || t.length > 140) return false;
  if (/^\$\$[\s\S]+\$\$$/.test(t)) return true;
  if (/[\u3400-\u9fff]/.test(t)) return false;
  return /[=≈≠≤≥]/.test(t) && /[A-Za-z\\α-ωΑ-ΩΔ]/.test(t);
 }
 function renderKatexSafe(tex, displayMode) {
  if (!window.katex) return esc(tex);
  try {
   return window.katex.renderToString(toTex(tex), { displayMode, throwOnError: false, strict: false });
  } catch {
   return esc(tex);
  }
 }
 function renderRichText(line) {
  let s = String(line || '');
  // Replace explicit $$...$$ or $...$ or \(...\)
  const tokens = [];
  const stash = (html) => { tokens.push(html); return `\uE000${tokens.length - 1}\uE001`; };
  s = s.replace(/\$\$([^$]+)\$\$/g, (_, m) => stash(renderKatexSafe(m, true)));
  s = s.replace(/(?<!\\)\$([^$\r\n]+)\$/g, (_, m) => stash(renderKatexSafe(m, false)));
  s = s.replace(/\\\((.+?)\\\)/g, (_, m) => stash(renderKatexSafe(m, false)));
  // Render standalone inline math tokens like -dc_{A}/dt, t_{1/2}, c_{A,0}, γ_sg, c_A^2
  s = s.replace(/(?<![A-Za-z0-9_])([-−]?d?[A-Za-zα-ωΑ-ΩΔ](?:[_^](?:\{[^{}\r\n]{1,24}\}|[A-Za-z0-9,+-]{1,4})){1,2}(?:\/d[A-Za-z])?)(?![A-Za-z0-9_])/g, (_, m) => stash(renderKatexSafe(m, false)));
  s = esc(s);
  s = s.replace(/\uE000(\d+)\uE001/g, (_, idx) => tokens[Number(idx)]);
  return s;
 }

 // ===== Theme & Layout Sync =====
 function applyTheme() {
  if (!state) return;
  document.documentElement.dataset.theme = state.theme.isDark ? 'dark' : 'light';
  document.documentElement.dataset.accent = state.theme.accent || 'indigo';
  $('sidebar').classList.toggle('collapsed', !!state.sidebarCollapsed);
 }

 // ===== Render Sidebar =====
 function renderSidebar() {
  const tree = $('course-tree');
  if (!state.courses || state.courses.length === 0) {
   tree.innerHTML = `<div style="padding:18px 10px;font-size:12.5px;color:var(--text-muted);text-align:center;">还没有课程<br/>点击右上角「新建」开始</div>`;
  } else {
   const html = [];
   for (const c of state.courses) {
    const isCourseSelected = c.id === state.selectedCourseId && !state.selectedChapterId && !state.pendingView;
    const isExpanded = c.id === state.selectedCourseId;
    html.push(`
     <div class="nav-row ${isCourseSelected ? 'active' : ''}" data-nav-course="${esc(c.id)}">
      <svg class="nav-icon" viewBox="0 0 24 24"><path d="M3 7a2 2 0 0 1 2-2h4l2 2h8a2 2 0 0 1 2 2v8a2 2 0 0 1-2 2H5a2 2 0 0 1-2-2V7Z"/></svg>
      <span class="nav-title">${c.pinned ? '★ ' : ''}${esc(c.title)}</span>
      ${c.pendingCount > 0 ? `<span class="nav-count hide-on-hover" title="${c.pendingCount} 条待归类">${c.pendingCount}</span>` : ''}
      <span class="nav-hover-actions">
       <button class="nav-mini-btn" data-act="new-ch" data-cid="${esc(c.id)}" title="新建章节"><svg viewBox="0 0 24 24"><line x1="12" y1="5" x2="12" y2="19"/><line x1="5" y1="12" x2="19" y2="12"/></svg></button>
       <button class="nav-mini-btn" data-act="course-menu" data-cid="${esc(c.id)}" title="更多"><svg viewBox="0 0 24 24"><circle cx="6" cy="12" r="1.4" fill="currentColor" stroke="none"/><circle cx="12" cy="12" r="1.4" fill="currentColor" stroke="none"/><circle cx="18" cy="12" r="1.4" fill="currentColor" stroke="none"/></svg></button>
      </span>
     </div>
    `);
    if (isExpanded) {
     for (const ch of c.chapters) {
      const chActive = ch.id === state.selectedChapterId && !state.pendingView;
      html.push(`
       <div class="nav-row chapter ${chActive ? 'active' : ''}" data-nav-course="${esc(c.id)}" data-nav-chapter="${esc(ch.id)}">
        <svg class="nav-icon" viewBox="0 0 24 24"><path d="M6 4h11a1 1 0 0 1 1 1v14l-4-2.5L10 19l-4-2.5V5a1 1 0 0 1 1-1Z"/></svg>
        <span class="nav-title">${ch.pinned ? '★ ' : ''}${esc(ch.title)}</span>
        ${ch.cardCount > 0 ? `<span class="nav-count hide-on-hover">${ch.cardCount}</span>` : ''}
        <span class="nav-hover-actions">
         <button class="nav-mini-btn" data-act="ch-menu" data-cid="${esc(c.id)}" data-chid="${esc(ch.id)}" title="章节菜单"><svg viewBox="0 0 24 24"><circle cx="6" cy="12" r="1.4" fill="currentColor" stroke="none"/><circle cx="12" cy="12" r="1.4" fill="currentColor" stroke="none"/><circle cx="18" cy="12" r="1.4" fill="currentColor" stroke="none"/></svg></button>
        </span>
       </div>
      `);
     }
     if (c.pendingCount > 0) {
      html.push(`
       <div class="nav-row pending ${state.pendingView ? 'active' : ''}" data-nav-course="${esc(c.id)}" data-nav-pending="1">
        <span class="nav-dot"></span>
        <span class="nav-title">待归类</span>
        <span class="nav-count">${c.pendingCount}</span>
       </div>
      `);
     }
    }
   }
   tree.innerHTML = html.join('');
  }

  // Outline section
  const outlineWrap = $('sidebar-outline');
  const lesson = state.currentLesson;
  const showOutline = state.activeTab === 'notes' && lesson && !state.pendingView;
  outlineWrap.classList.toggle('hidden', !showOutline);
  if (showOutline) {
   $('outline-label').textContent = (state.selectedChapterId ? '本章知识点' : '全课程知识点') + ' · ' + lesson.cards.length;
   const list = $('outline-list');
   if (lesson.cards.length === 0) {
    list.innerHTML = `<div style="padding:10px 8px;font-size:12px;color:var(--text-muted);">整理后知识点会出现在这里</div>`;
   } else {
    list.innerHTML = lesson.cards.map(c => `
     <div class="outline-item ${c.id === state.selectedCardId ? 'active' : ''}" data-jump-card="${esc(c.id)}">
      <div class="outline-item-title">${c.open ? '待弄懂 · ' : ''}${esc(c.title)}</div>
      <div class="outline-item-sub">${esc(c.chapterTitle)}</div>
     </div>
    `).join('');
   }
  }
 }

 // ===== Render Header & Toolbar =====
 function renderHeader() {
  const l = state.currentLesson;
  $('titlebar-target').textContent = '收图目标：' + state.captureLocation + (state.captureAutoChapter ? '（自动归章）' : '（直达该章）');
  if (!l) {
   $('breadcrumb').textContent = '学习空间';
   $('page-title').textContent = '从一节课开始';
   $('header-badges').innerHTML = '';
  } else {
   const curCourse = state.courses.find(c => c.id === l.id);
   const curCh = curCourse && state.selectedChapterId ? curCourse.chapters.find(x => x.id === state.selectedChapterId) : null;
   $('breadcrumb').textContent = state.pendingView ? `${l.title} / 待归类` : curCh ? `${l.title} / ${curCh.title}` : `学习空间 / ${l.title}`;
   $('page-title').textContent = state.pendingView ? '待归类素材' : curCh ? curCh.title : l.title;
   $('header-badges').innerHTML = `
    <span class="meta-pill">${l.totalEvidence} 条素材</span>
    <span class="meta-pill">${l.totalCards} 个知识点</span>
    <span class="meta-pill ${state.settings.hasKey ? 'accent' : ''}">${!state.settings.hasKey ? '仅本地模式' : state.settings.autoOrganize ? '自动整理已开' : '手动整理'}</span>
    <span class="meta-pill">${state.captureAutoChapter ? '自动归章' : '直达本章'}</span>
   `;
  }

  document.querySelectorAll('.seg-btn').forEach(b => b.classList.toggle('active', b.dataset.tab === state.activeTab));
  const recBtn = $('btn-record');
  recBtn.classList.toggle('recording', !!state.recording);
  $('btn-record-label').textContent = state.recording ? '结束录音' : '录音';

  const orgBtn = $('btn-organize');
  orgBtn.disabled = !!state.processing || !l || l.totalEvidence === 0;
  $('btn-organize-label').textContent = state.processing ? '正在整理…' : (l && l.totalCards > 0 ? '更新复习笔记' : '生成复习笔记');

  $('view-notes').classList.toggle('hidden', state.activeTab !== 'notes');
  $('view-inbox').classList.toggle('hidden', state.activeTab !== 'inbox');
  $('zoom-pill').classList.toggle('hidden', state.activeTab !== 'notes' || !l || (l.cards.length === 0 && (!l.allImages || l.allImages.length === 0)));
 }

 // ===== Render Notes View =====
 function renderNotes() {
  const box = $('notes-container');
  const l = state.currentLesson;
  if (!l || l.cards.length === 0) {
   const parts = [];
   // If there are captured images waiting, show a sleek elevated Surface card!
   if (l && l.allImages && l.allImages.length > 0) {
    freshImgIdx = Math.min(freshImgIdx, l.allImages.length - 1);
    const activeImg = l.allImages[freshImgIdx];
    parts.push(`
     <div class="fresh-card">
      <div class="fresh-card-head">
       <div class="fresh-card-title">
        <svg viewBox="0 0 24 24"><rect x="3" y="5" width="18" height="14" rx="2"/><circle cx="8.5" cy="10" r="1.5"/><path d="M21 16l-5-5-6 6-2-2-5 4"/></svg>
        <span>本课原图 · ${freshImgIdx + 1} / ${l.allImages.length}</span>
       </div>
       <div class="fresh-card-actions">
        <button class="pill-btn" data-lightbox="${esc(activeImg.url)}" data-evid="${esc(activeImg.id)}" data-cap="原图 ${freshImgIdx + 1} / ${l.allImages.length}">放大原图</button>
        ${l.allImages.length > 1 ? `<button class="pill-btn" id="btn-fresh-next">下一张</button>` : ''}
       </div>
      </div>
      <div class="fresh-img-stage" data-lightbox="${esc(activeImg.url)}" data-evid="${esc(activeImg.id)}" data-cap="原图 ${freshImgIdx + 1} / ${l.allImages.length}">
       <img src="${esc(activeImg.url)}" alt="原图" />
      </div>
     </div>
    `);
   }
   parts.push(`
    <div class="dropzone-card">
     <div class="dropzone-icon">
      <svg viewBox="0 0 24 24"><path d="M12 3l1.9 5.1L19 10l-5.1 1.9L12 17l-1.9-5.1L5 10l5.1-1.9L12 3Z"/></svg>
     </div>
     <h2 class="dropzone-title">${l ? '给「' + esc(l.title) + '」留一页笔记' : '给今天留一页清晰笔记'}</h2>
     <p class="dropzone-sub">直接将课件截图、手写照片拖到这里，或用下方快捷方式收集。无论是严肃网课还是随手便签，都会保留原件并整理成结构化讲义。</p>
     <div class="keycap-grid">
      <button class="keycap-btn" data-quick="capture"><span class="kbd">${esc(state.settings.captureShortcut)}</span><span>框选截图</span></button>
      <button class="keycap-btn" data-quick="paste"><span class="kbd">Ctrl+Alt+V</span><span>粘贴截图</span></button>
      <button class="keycap-btn" data-quick="record"><span class="kbd">悬浮球</span><span>口述「总结这张图」</span></button>
      <button class="keycap-btn" data-quick="note"><span class="kbd">文字</span><span>记一条便签</span></button>
     </div>
    </div>
   `);
   box.innerHTML = parts.join('');
   renderOutlineRail([]);
   return;
  }

  const parts = [];
  const entries = [];
  let chapIdx = 0;
  // Optional fresh captured image preview card when user just added a new screenshot
  if (state.freshImage && l.allImages && l.allImages.length > 0) {
   const idx = l.allImages.findIndex(x => x.id === state.freshImage);
   if (idx >= 0) {
    const img = l.allImages[idx];
    parts.push(`
     <div class="fresh-card">
      <div class="fresh-card-head">
       <div class="fresh-card-title">刚刚收下的原图</div>
       <div class="fresh-card-actions">
        <button class="pill-btn" data-lightbox="${esc(img.url)}" data-evid="${esc(img.id)}" data-cap="刚刚收下的原图">放大原图</button>
        <button class="pill-btn subtle" id="btn-dismiss-fresh">收起预览</button>
       </div>
      </div>
      <div class="fresh-img-stage" data-lightbox="${esc(img.url)}" data-evid="${esc(img.id)}" data-cap="刚刚收下的原图">
       <img src="${esc(img.url)}" alt="刚收原图" />
      </div>
     </div>
    `);
   }
  }

  let lastGroup = null;
  for (const c of l.cards) {
   if (!state.selectedChapterId && c.chapterTitle !== lastGroup) {
    lastGroup = c.chapterTitle;
    const chapId = 'chap-anchor-' + (++chapIdx);
    entries.push({ key: chapId, targetId: chapId, kind: 'chapter', label: c.chapterTitle || '未分章笔记' });
    parts.push(`
     <div class="chapter-divider" id="${chapId}">
      <span class="chapter-divider-text">${esc(c.chapterTitle)}</span>
      <span class="chapter-divider-line"></span>
     </div>
    `);
   }
   entries.push({ key: 'card-' + c.id, targetId: 'card-' + c.id, kind: 'card', label: c.title || '无标题笔记' });
   const bodyHtml = [];
   const paras = c.paragraphs || [];
   for (let i = 0; i < paras.length; i++) {
    const lines = paras[i] || [];
    for (const ln of lines) {
     if (!ln || !ln.trim()) continue;
     if (looksLikeFormulaLine(ln)) {
      const cleanTex = ln.trim().replace(/^\$\$|\$\$$/g, '');
      bodyHtml.push(`<div class="formula-block">${renderKatexSafe(cleanTex, true)}</div>`);
     } else {
      bodyHtml.push(`<p class="note-para">${renderRichText(ln)}</p>`);
     }
    }
    const figs = (c.figures || []).filter(f => f.afterParagraph === i + 1 && f.url);
    for (const f of figs) {
     bodyHtml.push(`
      <figure class="note-figure" data-lightbox="${esc(f.url)}" data-evid="${esc(f.sourceId)}" data-cap="${esc(f.caption)}">
       <img src="${esc(f.url)}" alt="${esc(f.caption)}" loading="lazy" />
       <figcaption>${esc(f.caption)} · 点击放大原图</figcaption>
      </figure>
     `);
    }
   }

   const qs = quizState[c.id] || { revealed: false, selected: -1, submitted: false };
   let quizHtml = '';
   if (c.quiz) {
    if (!qs.revealed) {
     quizHtml = `
      <div class="quiz-box">
       <div class="quiz-head">
        <span class="quiz-label">自测练习已就绪</span>
        <div class="quiz-footer">
         <button class="pill-btn" data-quiz-open="${esc(c.id)}">开始自测</button>
         <button class="pill-btn subtle" data-quiz-gen="${esc(c.id)}" data-choice="1" data-replace="1" ${state.quizBusy ? 'disabled' : ''}>重出单选</button>
         <button class="pill-btn subtle" data-quiz-gen="${esc(c.id)}" data-choice="0" data-replace="1" ${state.quizBusy ? 'disabled' : ''}>换问答题</button>
        </div>
       </div>
      </div>
     `;
    } else {
     const opts = c.quizOptions;
     let optsHtml = '';
     if (opts && opts.length === 4) {
      optsHtml = `<div class="quiz-options">` + opts.map((op, idx) => {
       let cls = 'quiz-opt';
       if (qs.submitted) {
        if (idx === c.correctOption) cls += ' correct';
        else if (idx === qs.selected) cls += ' wrong';
       } else if (idx === qs.selected) cls += ' selected';
       return `<button class="${cls}" data-quiz-pick="${esc(c.id)}" data-idx="${idx}" ${qs.submitted ? 'disabled' : ''}>
        <span class="quiz-opt-letter">${String.fromCharCode(65 + idx)}</span>
        <span>${renderRichText(op)}</span>
       </button>`;
      }).join('') + `</div>`;
     }
     quizHtml = `
      <div class="quiz-box">
       <div class="quiz-head">
        <span class="quiz-label">${opts ? '单选自测' : '问答题自测'}</span>
        <button class="pill-btn subtle" data-quiz-close="${esc(c.id)}">收起自测</button>
       </div>
       <div class="quiz-question">${renderRichText(c.quiz)}</div>
       ${optsHtml}
       ${qs.submitted ? `<div class="quiz-answer"><strong>${opts ? (qs.selected === c.correctOption ? '答对了 · ' : '正确答案是 ' + String.fromCharCode(65 + c.correctOption) + ' · ') : '参考解析 · '}</strong>${renderRichText(c.answer)}</div>` : ''}
       <div class="quiz-footer" style="margin-top:10px;">
        ${!qs.submitted ? `<button class="pill-btn primary" data-quiz-submit="${esc(c.id)}" ${opts && qs.selected < 0 ? 'disabled' : ''}>${opts ? '提交答案' : '显示解析'}</button>` : `<button class="pill-btn" data-quiz-close="${esc(c.id)}">完成自测</button>`}
       </div>
      </div>
     `;
    }
   } else {
    quizHtml = `
     <div class="quiz-box">
      <div class="quiz-head">
       <span class="quiz-label" style="color:var(--text-muted);">想检验掌握情况？</span>
       <div class="quiz-footer">
        <button class="pill-btn" data-quiz-gen="${esc(c.id)}" data-choice="1" data-replace="0" ${state.quizBusy ? 'disabled' : ''}>${state.quizBusy ? '出题中…' : '生成自测题'}</button>
       </div>
      </div>
     </div>
    `;
   }

   if (editingCardId === c.id) {
    parts.push(`
     <article class="note-card is-editing ${c.open ? 'is-open' : ''}" id="card-${esc(c.id)}">
      <div class="note-eyebrow">正在正文编辑 · ${esc(c.chapterTitle)} · Ctrl+S 保存 / Esc 取消</div>
      <input class="inline-title-input" id="ie-title" value="${esc(c.title)}" placeholder="输入知识点标题" />
      <div style="margin-top:12px;">
       <textarea class="inline-body-input" id="ie-body" placeholder="直接在这里编辑正文，支持 LaTeX 公式如 $t_{1/2}=1/(kc_{A,0})$">${esc(c.body)}</textarea>
      </div>
      <div class="inline-edit-extra ${editingShowQuiz ? '' : 'hidden'}" id="ie-extra">
       <div class="field"><label>自测问题（可选）</label><input id="ie-quiz" value="${esc(c.quiz || '')}" /></div>
       <div class="field"><label>参考解析（可选）</label><textarea id="ie-ans" style="min-height:64px;">${esc(c.answer || '')}</textarea></div>
      </div>
      <div class="inline-edit-bar">
       <div class="inline-edit-left">
        <label><input type="checkbox" id="ie-open" ${c.open ? 'checked' : ''} /><span>标为待弄懂</span></label>
        <button class="pill-btn subtle" id="ie-toggle-quiz">${editingShowQuiz ? '收起自测编辑' : '编辑自测题…'}</button>
       </div>
       <div class="inline-edit-actions">
        <button class="pill-btn" id="ie-cancel">取消</button>
        <button class="pill-btn primary" id="ie-save">保存修改</button>
       </div>
      </div>
     </article>
    `);
    continue;
   }

   parts.push(`
    <article class="note-card ${c.open ? 'is-open' : ''} ${c.id === state.selectedCardId ? 'is-focused' : ''}" id="card-${esc(c.id)}">
     <div class="note-card-head">
      <div>
       <div class="note-eyebrow">${c.open ? '待弄懂' : c.requestEvidenceId ? '按口述要求整理' : '复习笔记'} · ${esc(c.chapterTitle)}</div>
       <h2 class="note-title">${esc(c.title)}</h2>
      </div>
      <div class="note-card-tools">
       <button class="icon-btn" data-edit-card="${esc(c.id)}" title="直接在正文里编辑">
        <svg viewBox="0 0 24 24"><path d="M12 20h9"/><path d="M16.5 3.5a2.1 2.1 0 0 1 3 3L7 19l-4 1 1-4Z"/></svg>
       </button>
       ${c.sources && c.sources.length ? `<button class="icon-btn" data-find-source="${esc(c.sources[0])}" title="追溯原始素材"><svg viewBox="0 0 24 24"><path d="M10 13a5 5 0 0 0 7.54.54l3-3a5 5 0 0 0-7.07-7.07l-1.72 1.71"/><path d="M14 11a5 5 0 0 0-7.54-.54l-3 3a5 5 0 0 0 7.07 7.07l1.71-1.71"/></svg></button>` : ''}
      </div>
     </div>
     <div class="note-body">${bodyHtml.join('')}</div>
     ${quizHtml}
    </article>
   `);
  }
  box.innerHTML = parts.join('');
  if (editingCardId) wireInlineEditor();
  renderOutlineRail(entries);
 }

 // ===== Left Quick-Jump Outline Rail (Classic CourseRail Reimagined) =====
 function renderOutlineRail(entries) {
  outlineEntries = entries || [];
  const rail = $('note-rail');
  const ticksEl = $('rail-ticks');
  const listEl = $('rail-list');
  const countEl = $('rail-count');
  if (!rail || !ticksEl || !listEl) return;
  if (!outlineEntries.length) {
   rail.classList.add('hidden');
   ticksEl.innerHTML = '';
   listEl.innerHTML = '';
   outlineActiveKey = '';
   return;
  }
  rail.classList.remove('hidden');
  const cardCount = outlineEntries.filter(x => x.kind === 'card').length;
  if (countEl) countEl.textContent = cardCount + ' 条';
  ticksEl.innerHTML = outlineEntries.map(it =>
   `<button class="rail-tick ${it.kind === 'chapter' ? 'is-chapter' : 'is-card'}" data-rail-key="${esc(it.key)}" title="${esc(it.label)}"><span class="bar"></span></button>`
  ).join('');
  listEl.innerHTML = outlineEntries.map(it =>
   `<button class="rail-item ${it.kind === 'chapter' ? 'is-chapter' : 'is-card'}" data-rail-key="${esc(it.key)}" title="${esc(it.label)}"><span class="ri-dot"></span><span class="ri-label">${esc(it.label)}</span></button>`
  ).join('');
  requestAnimationFrame(updateOutlineActive);
 }

 function ensureVisibleInContainer(container, child) {
  if (!container || !child) return;
  const cRect = container.getBoundingClientRect();
  const eRect = child.getBoundingClientRect();
  if (eRect.top < cRect.top + 6) {
   container.scrollTop += (eRect.top - cRect.top - 6);
  } else if (eRect.bottom > cRect.bottom - 6) {
   container.scrollTop += (eRect.bottom - cRect.bottom + 6);
  }
 }

 function scrollNotesToElement(el, smooth = true) {
  const scroller = $('notes-scroll');
  if (!scroller || !el) return;
  const scRect = scroller.getBoundingClientRect();
  const elRect = el.getBoundingClientRect();
  const nextTop = Math.max(0, scroller.scrollTop + (elRect.top - scRect.top) - 18);
  scroller.scrollTo({ top: nextTop, behavior: smooth ? 'smooth' : 'auto' });
 }

 function setOutlineActive(key) {
  if (!key || key === outlineActiveKey) return;
  outlineActiveKey = key;
  const rail = $('note-rail');
  if (!rail) return;
  for (const el of rail.querySelectorAll('[data-rail-key]')) {
   const on = el.dataset.railKey === key;
   el.classList.toggle('is-active', on);
  }
  const activeItem = rail.querySelector('.rail-item.is-active');
  if (activeItem && (rail.matches(':hover') || rail.classList.contains('is-open'))) {
   ensureVisibleInContainer($('rail-list'), activeItem);
  }
  const activeTick = rail.querySelector('.rail-tick.is-active');
  if (activeTick) {
   ensureVisibleInContainer($('rail-ticks'), activeTick);
  }
 }

 function updateOutlineActive() {
  if (!outlineEntries.length || Date.now() < outlineJumpLockUntil) return;
  const scroller = $('notes-scroll');
  if (!scroller) return;
  const topLine = scroller.getBoundingClientRect().top + 72;
  let picked = outlineEntries[0].key;
  for (const it of outlineEntries) {
   const el = document.getElementById(it.targetId);
   if (!el) continue;
   if (el.getBoundingClientRect().top <= topLine) picked = it.key;
   else break;
  }
  // If scrolled to the very bottom, highlight the last entry
  if (scroller.scrollTop + scroller.clientHeight >= scroller.scrollHeight - 16) {
   picked = outlineEntries[outlineEntries.length - 1].key;
  }
  setOutlineActive(picked);
 }

 function jumpToOutline(key, smooth = true) {
  const entry = outlineEntries.find(x => x.key === key);
  if (!entry) return;
  const el = document.getElementById(entry.targetId);
  if (!el) return;
  outlineJumpLockUntil = Date.now() + (smooth ? 380 : 140);
  scrollNotesToElement(el, smooth);
  setOutlineActive(key);
  if (entry.kind === 'card') {
   el.classList.remove('is-jump-flash');
   void el.offsetWidth;
   el.classList.add('is-jump-flash');
   setTimeout(() => el.classList.remove('is-jump-flash'), 1000);
  }
 }

 function autoGrowTextarea(el) {
  if (!el) return;
  el.style.height = 'auto';
  el.style.height = Math.max(140, el.scrollHeight + 4) + 'px';
 }
 function saveInlineEdit() {
  if (!editingCardId) return;
  const titleEl = $('ie-title'), bodyEl = $('ie-body'), quizEl = $('ie-quiz'), ansEl = $('ie-ans'), openEl = $('ie-open');
  if (!titleEl || !bodyEl) return;
  const title = titleEl.value.trim();
  if (!title) { titleEl.focus(); return; }
  const id = editingCardId;
  editingCardId = null; editingShowQuiz = false;
  post({
   type: 'saveCard', id, title,
   body: bodyEl.value,
   quiz: quizEl ? quizEl.value : '',
   answer: ansEl ? ansEl.value : '',
   open: openEl ? openEl.checked : false
  });
 }
 function cancelInlineEdit() {
  if (!editingCardId) return;
  editingCardId = null; editingShowQuiz = false;
  renderNotes();
 }
 function wireInlineEditor() {
  const bodyEl = $('ie-body');
  if (bodyEl) {
   autoGrowTextarea(bodyEl);
   bodyEl.addEventListener('input', () => autoGrowTextarea(bodyEl));
   bodyEl.focus();
  }
  const tq = $('ie-toggle-quiz');
  if (tq) tq.onclick = () => {
   editingShowQuiz = !editingShowQuiz;
   const ex = $('ie-extra');
   if (ex) ex.classList.toggle('hidden', !editingShowQuiz);
   tq.textContent = editingShowQuiz ? '收起自测编辑' : '编辑自测题…';
  };
  const sv = $('ie-save'); if (sv) sv.onclick = saveInlineEdit;
  const cc = $('ie-cancel'); if (cc) cc.onclick = cancelInlineEdit;
 }

 // ===== Render Inbox View =====
 function renderInbox() {
  const l = state.currentLesson;
  $('btn-trash').classList.toggle('active', !!state.inTrash);
  document.querySelectorAll('#inbox-filters .chip[data-kind]').forEach(c => c.classList.toggle('active', c.dataset.kind === inboxKind));

  const listEl = $('inbox-items');
  const detailEl = $('inbox-detail');
  if (!l) {
   listEl.innerHTML = '';
   detailEl.innerHTML = `<div class="detail-card"><div style="color:var(--text-muted);text-align:center;padding:30px;">请先新建一门课程。</div></div>`;
   return;
  }

  let rows = l.evidence || [];
  if (inboxKind === 'image') rows = rows.filter(e => e.isImage);
  if (inboxKind === 'audio') rows = rows.filter(e => e.isAudio);
  if (inboxKind === 'text') rows = rows.filter(e => !e.isImage && !e.isAudio);
  if (inboxQuery.trim()) {
   const q = inboxQuery.trim().toLowerCase();
   rows = rows.filter(e => (e.text || '').toLowerCase().includes(q) || (e.kind || '').toLowerCase().includes(q) || (e.chapterTitle || '').toLowerCase().includes(q));
  }

  if (rows.length === 0) {
   listEl.innerHTML = `<div style="padding:26px 12px;text-align:center;font-size:12.5px;color:var(--text-muted);">${state.inTrash ? '回收站里没有素材' : '没有符合条件的素材'}</div>`;
   detailEl.innerHTML = `<div class="detail-card"><div style="color:var(--text-muted);text-align:center;padding:36px;">拖入截图、点击「截图」或「录音」即可收集素材。</div></div>`;
   return;
  }

  let selected = rows.find(x => x.id === state.selectedEvidenceId) || rows[0];
  state.selectedEvidenceId = selected.id;

  listEl.innerHTML = rows.map(e => {
   const title = (e.text || '').trim() ? e.text.trim().replace(/\s+/g, ' ').slice(0, 32) : (e.isAudio ? '未转写录音' : e.kind);
   const thumb = e.isImage && e.url
    ? `<img src="${esc(e.url)}" alt="" loading="lazy"/>`
    : e.isAudio
     ? `<svg viewBox="0 0 24 24"><rect x="9" y="3" width="6" height="11" rx="3"/><path d="M5 11a7 7 0 0 0 14 0"/></svg>`
     : `<svg viewBox="0 0 24 24"><line x1="4" y1="7" x2="20" y2="7"/><line x1="4" y1="12" x2="16" y2="12"/><line x1="4" y1="17" x2="13" y2="17"/></svg>`;
   return `
    <div class="ev-row ${e.id === selected.id ? 'active' : ''}" data-pick-ev="${esc(e.id)}">
     <div class="ev-thumb">${thumb}</div>
     <div class="ev-meta">
      <div class="ev-title">${esc(title)}</div>
      <div class="ev-sub">
       <span class="tag ${!e.chapterId ? 'pending' : ''}">${esc(e.chapterTitle)}</span>
       ${e.isDirective ? '<span class="tag directive">整理要求</span>' : ''}
       <span>${esc((e.at || '').slice(11, 16))}</span>
      </div>
     </div>
    </div>
   `;
  }).join('');

  // Detail pane
  const curCourse = state.courses.find(c => c.id === l.id);
  const chapters = curCourse ? curCourse.chapters : [];
  detailEl.innerHTML = `
   <div class="detail-card">
    <div class="detail-head">
     <div>
      <h3 class="detail-title">${esc(selected.kind)} · ${esc(selected.chapterTitle)}</h3>
      <div style="font-size:12px;color:var(--text-muted);margin-top:2px;">采集时间：${esc(selected.at)}</div>
     </div>
     <div class="detail-actions">
      ${!state.inTrash && selected.isImage ? `<button class="pill-btn" id="ev-vision-retry" ${state.retryingId === selected.id ? 'disabled' : ''}>${state.retryingId === selected.id ? '识图中…' : 'AI 重新看图'}</button>` : ''}
      ${!state.inTrash && chapters.length > 0 ? `<button class="pill-btn" id="ev-move">归入章节…</button>` : ''}
      ${!state.inTrash ? `<button class="pill-btn" id="ev-edit-text">修改原文</button>` : ''}
      ${selected.resultCardId ? `<button class="pill-btn primary" id="ev-open-result">查看整理结果</button>` : ''}
      ${!state.inTrash && !selected.isDirective && selected.text ? `<button class="pill-btn" id="ev-make-req">按这段话整理</button>` : ''}
      ${selected.file ? `<button class="pill-btn subtle" id="ev-open-ext">打开原件</button>` : ''}
      <button class="pill-btn subtle" id="ev-toggle-del" style="color:${state.inTrash ? 'var(--accent)' : 'var(--danger)'};">${state.inTrash ? '恢复素材' : '移到已删除'}</button>
     </div>
    </div>
    ${selected.isImage && selected.url ? `
     <div class="detail-img-wrap" data-lightbox="${esc(selected.url)}" data-evid="${esc(selected.id)}" data-cap="${esc(selected.kind)} · ${esc(selected.at)}">
      <img src="${esc(selected.url)}" alt="素材原图" />
     </div>
    ` : ''}
    ${selected.isAudio && selected.url ? `
     <div style="display:flex;align-items:center;gap:10px;">
      <audio class="audio-player" controls src="${esc(selected.url)}"></audio>
      <button class="pill-btn" id="ev-retry-asr" ${state.retryingId === selected.id ? 'disabled' : ''}>${state.retryingId === selected.id ? '转写中…' : '重试转写'}</button>
     </div>
    ` : ''}
    ${selected.boundImageId ? `
     <div class="bound-ref-chip">
      ${selected.boundImageUrl ? `<img src="${esc(selected.boundImageUrl)}" data-lightbox="${esc(selected.boundImageUrl)}" data-evid="${esc(selected.boundImageId)}" data-cap="口述绑定的具体原图" alt="" />` : ''}
      <div>
       <div style="font-weight:600;color:var(--text-primary);">已绑定具体原图</div>
       <div>说「这张图 / 我传的截图」时将精准只整理此原图，绝不误用其他图片。</div>
      </div>
     </div>
    ` : ''}
    <div>
     <div style="font-size:12px;font-weight:600;color:var(--text-secondary);margin-bottom:6px;">识别与文本内容</div>
     <div class="detail-text-box">${selected.text ? esc(selected.text) : '<span style="color:var(--text-muted);">暂无识别文本，可点击「修改原文」补充或点「生成复习笔记」自动识别。</span>'}</div>
    </div>
   </div>
  `;

  // Bind detail buttons
  const vr = $('ev-vision-retry');
  if (vr) vr.onclick = () => post({ type: 'reDescribeImage', evidenceId: selected.id });
  const mv = $('ev-move');
  if (mv) mv.onclick = (ev) => showPopover(ev.currentTarget, chapters.map(ch => ({
   label: ch.title, onClick: () => post({ type: 'moveEvidence', courseId: l.id, evidenceId: selected.id, chapterId: ch.id })
  })));
  const ed = $('ev-edit-text');
  if (ed) ed.onclick = () => openPromptModal('修改素材原文', '更正识别错误或补充说明', selected.text || '', true, (val) => {
   post({ type: 'editEvidence', courseId: l.id, evidenceId: selected.id, text: val });
  });
  const opRes = $('ev-open-result');
  if (opRes) opRes.onclick = () => {
   post({ type: 'selectCard', cardId: selected.resultCardId });
   post({ type: 'setTab', tab: 'notes' });
  };
  const mkReq = $('ev-make-req');
  if (mkReq) mkReq.onclick = () => openPromptModal('按这段话整理', '编辑整理要求', selected.text || '', true, (val) => {
   post({ type: 'addStudyRequest', text: val, chapterId: selected.chapterId || '' });
  });
  const opExt = $('ev-open-ext');
  if (opExt) opExt.onclick = () => post({ type: 'openExternalFile', courseId: l.id, evidenceId: selected.id });
  const delBtn = $('ev-toggle-del');
  if (delBtn) delBtn.onclick = () => post({ type: 'deleteEvidence', courseId: l.id, evidenceId: selected.id, deleted: !state.inTrash });
  const asr = $('ev-retry-asr');
  if (asr) asr.onclick = () => post({ type: 'retryTranscribe', evidenceId: selected.id });
 }

 function renderStatus() {
  $('status-text').textContent = state.status.text || '就绪';
  $('status-dot').className = 'status-dot ' + (state.status.level || '');
  $('status-hint').textContent = `${state.settings.captureShortcut} 框选截图 · Ctrl+Alt+V 粘贴`;
 }

 function renderAll() {
  if (!state) return;
  applyTheme();
  renderSidebar();
  renderHeader();
  if (state.activeTab === 'notes') {
   const stillHasCard = editingCardId && state.currentLesson && state.currentLesson.cards.some(c => c.id === editingCardId);
   if (editingCardId && !stillHasCard) { editingCardId = null; editingShowQuiz = false; }
   if (!editingCardId) renderNotes();
  } else {
   editingCardId = null; editingShowQuiz = false;
   renderInbox();
  }
  renderStatus();
 }

 // ===== Popover & Modals =====
 function hidePopover() { $('popover-menu').classList.add('hidden'); }
 function showPopover(anchor, items) {
  const menu = $('popover-menu');
  menu.innerHTML = items.map((it, idx) => it.sep ? `<div class="pop-sep"></div>` : `
   <button class="pop-item ${it.danger ? 'danger' : ''}" data-pop-idx="${idx}">
    <span>${esc(it.label)}</span>
    ${it.hint ? `<span class="pop-hint">${esc(it.hint)}</span>` : ''}
   </button>
  `).join('');
  menu.classList.remove('hidden');
  const r = anchor.getBoundingClientRect();
  const mw = menu.offsetWidth || 190, mh = menu.offsetHeight || 160;
  let x = Math.min(window.innerWidth - mw - 10, Math.max(10, r.right - mw));
  let y = r.bottom + 6 + mh <= window.innerHeight - 10 ? r.bottom + 6 : Math.max(10, r.top - mh - 6);
  menu.style.left = x + 'px'; menu.style.top = y + 'px';
  menu.querySelectorAll('.pop-item').forEach(btn => {
   btn.onclick = () => { hidePopover(); items[Number(btn.dataset.popIdx)].onClick(); };
  });
 }

 function closeModal() { $('modal-backdrop').classList.add('hidden'); }
 function openModal(title, bodyHtml, footHtml) {
  $('modal-dialog').innerHTML = `
   <div class="modal-head">
    <h3 class="modal-title">${esc(title)}</h3>
    <button class="icon-btn" id="modal-x"><svg viewBox="0 0 24 24"><line x1="6" y1="6" x2="18" y2="18"/><line x1="18" y1="6" x2="6" y2="18"/></svg></button>
   </div>
   <div class="modal-body">${bodyHtml}</div>
   ${footHtml ? `<div class="modal-foot">${footHtml}</div>` : ''}
  `;
  $('modal-backdrop').classList.remove('hidden');
  $('modal-x').onclick = closeModal;
 }

 function openPromptModal(title, label, initial, multiline, onSubmit) {
  openModal(title, `
   <div class="field">
    <label>${esc(label)}</label>
    ${multiline ? `<textarea id="m-input">${esc(initial)}</textarea>` : `<input id="m-input" type="text" value="${esc(initial)}" />`}
   </div>
  `, `<button class="pill-btn" id="m-cancel">取消</button><button class="pill-btn primary" id="m-ok">确定</button>`);
  const inp = $('m-input'); inp.focus(); if (!multiline) inp.select();
  const submit = () => { const v = inp.value; closeModal(); onSubmit(v); };
  $('m-cancel').onclick = closeModal;
  $('m-ok').onclick = submit;
  if (!multiline) inp.onkeydown = (e) => { if (e.key === 'Enter') submit(); };
 }

 function openCardEditor(card) {
  const isNew = !card;
  openModal(isNew ? '添加知识点' : '编辑知识点', `
   <div class="field"><label>标题</label><input id="c-title" value="${esc(card ? card.title : '')}" placeholder="输入知识点标题" /></div>
   <div class="field"><label>正文（支持 LaTeX 公式如 $t_{1/2}=1/(kc_{A,0})$）</label><textarea id="c-body">${esc(card ? card.body : '')}</textarea></div>
   <div class="field"><label>自测问题（可选）</label><input id="c-quiz" value="${esc(card ? card.quiz : '')}" /></div>
   <div class="field"><label>参考解析（可选）</label><textarea id="c-ans" style="min-height:68px;">${esc(card ? card.answer : '')}</textarea></div>
   <label class="toggle-row"><span>标为「待弄懂」</span><input type="checkbox" id="c-open" ${card && card.open ? 'checked' : ''} /></label>
  `, `<button class="pill-btn" id="m-cancel">取消</button><button class="pill-btn primary" id="m-ok">保存</button>`);
  $('m-cancel').onclick = closeModal;
  $('m-ok').onclick = () => {
   const title = $('c-title').value.trim();
   if (!title) return;
   post({ type: 'saveCard', id: card ? card.id : '', title, body: $('c-body').value, quiz: $('c-quiz').value, answer: $('c-ans').value, open: $('c-open').checked });
   closeModal();
  };
 }

 function openSettingsModal() {
  const s = state.settings;
  let curTheme = s.themeMode || 'dark';
  let curAccent = s.accentColor || 'indigo';
  openModal('设置中心', `
   <div class="field">
    <label>外观主题</label>
    <div class="segmented" id="set-theme-seg">
     <button class="seg-btn ${curTheme === 'dark' ? 'active' : ''}" data-tm="dark">暗黑炭灰</button>
     <button class="seg-btn ${curTheme === 'light' ? 'active' : ''}" data-tm="light">暖白纸感</button>
     <button class="seg-btn ${curTheme === 'system' ? 'active' : ''}" data-tm="system">跟随系统</button>
    </div>
   </div>
   <div class="field">
    <label>点缀强调色</label>
    <div class="swatch-row" id="set-swatches">
     <button class="swatch ${curAccent === 'indigo' ? 'active' : ''}" data-ac="indigo" style="background:#6886ff;" title="靛蓝"></button>
     <button class="swatch ${curAccent === 'sage' || curAccent === 'pine' ? 'active' : ''}" data-ac="sage" style="background:#44c48c;" title="鼠尾草绿"></button>
     <button class="swatch ${curAccent === 'amber' || curAccent === 'clay' ? 'active' : ''}" data-ac="amber" style="background:#e59556;" title="陶土暖橙"></button>
     <button class="swatch ${curAccent === 'rose' ? 'active' : ''}" data-ac="rose" style="background:#e07696;" title="蔷薇粉"></button>
    </div>
   </div>
   <div class="field">
    <label>全局截图快捷键</label>
    <input id="set-hotkey" value="${esc(s.captureShortcut)}" placeholder="例如 Ctrl+Alt+S" />
   </div>
   <label class="toggle-row"><span>收到新素材后自动整理</span><input type="checkbox" id="set-auto" ${s.autoOrganize ? 'checked' : ''} /></label>
   <label class="toggle-row"><span>截图待确认窗口靠屏幕上沿显示</span><input type="checkbox" id="set-ptop" ${s.previewTop ? 'checked' : ''} /></label>
   <label class="toggle-row"><span>启动时默认进入收集箱</span><input type="checkbox" id="set-inbox" ${s.launchInbox ? 'checked' : ''} /></label>
   <div class="pop-sep"></div>
   <div class="field">
    <label>AI 整理服务地址与模型</label>
    <div style="display:grid;grid-template-columns:1.5fr 1fr;gap:8px;">
     <input id="ai-base" value="${esc(s.apiBase)}" placeholder="https://api.deepseek.com" />
     <input id="ai-model" value="${esc(s.apiModel)}" placeholder="deepseek-flash" />
    </div>
   </div>
   <div class="field">
    <label>整理 API 密钥（Windows DPAPI 加密保护 · ${s.hasKey ? '已配置，留空保持不变' : '尚未配置'}）</label>
    <input id="ai-key" type="password" placeholder="${s.hasKey ? '留空不变，输入 !clear 可清除' : '粘贴您的 API 密钥'}" />
   </div>
   <div class="field">
    <label>语音转写地址 / 模型 / 密钥（用 DeepSeek 默认语音时密钥可留空）</label>
    <div style="display:grid;grid-template-columns:1.3fr 1fr;gap:8px;margin-bottom:6px;">
     <input id="asr-base" value="${esc(s.speechBase)}" />
     <input id="asr-model" value="${esc(s.speechModel)}" />
    </div>
    <input id="asr-key" type="password" placeholder="${s.hasSpeechKey ? '已单独配置，留空不变' : '留空复用整理密钥'}" />
   </div>
  `, `<button class="pill-btn" id="m-cancel">关闭</button><button class="pill-btn primary" id="m-save">保存全部设置</button>`);

  document.querySelectorAll('#set-theme-seg .seg-btn').forEach(b => b.onclick = () => {
   curTheme = b.dataset.tm;
   document.querySelectorAll('#set-theme-seg .seg-btn').forEach(x => x.classList.toggle('active', x === b));
  });
  document.querySelectorAll('#set-swatches .swatch').forEach(b => b.onclick = () => {
   curAccent = b.dataset.ac;
   document.querySelectorAll('#set-swatches .swatch').forEach(x => x.classList.toggle('active', x === b));
  });
  $('m-cancel').onclick = closeModal;
  $('m-save').onclick = () => {
   post({
    type: 'saveSettings',
    themeMode: curTheme, accentColor: curAccent,
    captureShortcut: $('set-hotkey').value.trim(),
    autoOrganize: $('set-auto').checked,
    previewTop: $('set-ptop').checked,
    launchInbox: $('set-inbox').checked
   });
   post({
    type: 'saveAiSettings',
    apiBase: $('ai-base').value.trim(),
    apiModel: $('ai-model').value.trim(),
    apiKey: $('ai-key').value,
    speechBase: $('asr-base').value.trim(),
    speechModel: $('asr-model').value.trim(),
    speechKey: $('asr-key').value,
    autoOrganize: $('set-auto').checked
   });
   closeModal();
  };
 }

 function openArchivesModal() {
  const archivedCourses = state.archivedCourses || [];
  const curCourse = state.courses.find(c => c.id === state.selectedCourseId);
  const archivedChs = curCourse ? (curCourse.archivedChapters || []) : [];
  const courseHtml = archivedCourses.length === 0 ? `<div class="field-hint">没有已归档课程</div>` : archivedCourses.map(c => `
   <div class="toggle-row">
    <div><div style="font-weight:600;">${esc(c.title)}</div><div class="field-hint">归档于 ${esc(c.archivedAt || c.at)}</div></div>
    <div style="display:flex;gap:6px;">
     <button class="pill-btn" data-restore-c="${esc(c.id)}">恢复</button>
     <button class="pill-btn subtle" style="color:var(--danger);" data-del-c="${esc(c.id)}">删除</button>
    </div>
   </div>
  `).join('');
  const chHtml = archivedChs.length === 0 ? `<div class="field-hint">当前课程没有已归档章节</div>` : archivedChs.map(ch => `
   <div class="toggle-row">
    <div><div style="font-weight:600;">${esc(ch.title)}</div><div class="field-hint">归档于 ${esc(ch.archivedAt || ch.at)}</div></div>
    <button class="pill-btn" data-restore-ch="${esc(ch.id)}">恢复</button>
   </div>
  `).join('');
  openModal('已归档内容', `
   <div class="field"><label>已归档课程</label>${courseHtml}</div>
   ${curCourse ? `<div class="field"><label>「${esc(curCourse.title)}」已归档章节</label>${chHtml}</div>` : ''}
  `, `<button class="pill-btn" id="m-cancel">关闭</button>`);
  $('m-cancel').onclick = closeModal;
  document.querySelectorAll('[data-restore-c]').forEach(b => b.onclick = () => { post({ type: 'archiveCourse', courseId: b.dataset.restoreC, archived: false }); closeModal(); });
  document.querySelectorAll('[data-del-c]').forEach(b => b.onclick = () => { post({ type: 'deleteArchivedCourse', courseId: b.dataset.delC }); closeModal(); });
  document.querySelectorAll('[data-restore-ch]').forEach(b => b.onclick = () => { post({ type: 'archiveChapter', courseId: curCourse.id, chapterId: b.dataset.restoreCh, archived: false }); closeModal(); });
 }

 function openHelpModal() {
  openModal('随课 4.0 快速上手', `
   <div style="display:flex;flex-direction:column;gap:10px;font-size:13.5px;line-height:1.75;color:var(--text-secondary);">
    <div><strong style="color:var(--text-primary);">1. 悬浮球按最后选中目录精准收图</strong><br/>选中具体子章时，拖图/右键粘贴/截图直接进入该子章；选中课程父目录时，只确定课程，章节自动归类（拿不准进「待归类」）。</div>
    <div><strong style="color:var(--text-primary);">2. 口述「这张图 / 我传的截图」精准绑定原图</strong><br/>点击录音瞬间即锁定当前课程与最新原图 ID；录音中途新增图片或切课都不会篡改绑定目标。</div>
    <div><strong style="color:var(--text-primary);">3. 严肃网课与随手便签都好用</strong><br/>无论是物理化学公式还是随手截的备忘清单，都能自动建章整理并支持 KaTeX 数学排版与离线网页导出。</div>
   </div>
  `, `<button class="pill-btn primary" id="m-ok">知道了</button>`);
  $('m-ok').onclick = closeModal;
 }

 // ===== Lightbox =====
 function openLightbox(url, evid, caption) {
  lightboxMeta = { url, evid };
  $('lightbox-img').src = url;
  $('lightbox-caption').textContent = caption || '原图预览';
  $('lightbox').classList.remove('hidden');
 }
 function closeLightbox() { $('lightbox').classList.add('hidden'); lightboxMeta = null; }

 // ===== Global Event Wiring =====
 $('titlebar-drag').addEventListener('mousedown', (e) => { if (e.button === 0 && e.detail === 1) post({ type: 'windowDrag' }); });
 $('titlebar-drag').addEventListener('dblclick', () => post({ type: 'windowMax' }));
 $('win-min').onclick = () => post({ type: 'windowMin' });
 $('win-max').onclick = () => post({ type: 'windowMax' });
 $('win-close').onclick = () => post({ type: 'windowClose' });
 $('btn-ball').onclick = () => post({ type: 'hideToBall' });
 $('btn-sidebar').onclick = () => post({ type: 'toggleSidebar' });
 function applyHeaderCollapsed() {
  const hdr = $('page-header');
  const btn = $('btn-header');
  if (hdr) hdr.classList.toggle('collapsed', headerCollapsed);
  if (btn) {
   btn.classList.toggle('is-toggled', headerCollapsed);
   btn.title = headerCollapsed ? '展开顶部工具栏' : '折叠顶部工具栏';
  }
 }
 applyHeaderCollapsed();
 $('btn-header').onclick = () => {
  headerCollapsed = !headerCollapsed;
  try { localStorage.setItem('studyleaf.headerCollapsed', headerCollapsed ? '1' : '0'); } catch {}
  applyHeaderCollapsed();
 };

 $('btn-new-course').onclick = () => openPromptModal('新建课程 / 便签本', '名称（例如：物理化学、C++ 或 随手便签）', '', false, (v) => v.trim() && post({ type: 'createCourse', title: v.trim() }));
 $('btn-new-card').onclick = () => openCardEditor(null);
 $('btn-settings').onclick = openSettingsModal;
 $('btn-archives').onclick = openArchivesModal;
 $('btn-help').onclick = openHelpModal;

 document.querySelectorAll('.seg-btn').forEach(b => b.onclick = () => post({ type: 'setTab', tab: b.dataset.tab }));
 $('btn-capture').onclick = () => post({ type: 'captureArea' });
 $('btn-record').onclick = () => post({ type: 'toggleRecord' });
 $('btn-organize').onclick = () => post({ type: 'organize' });

 $('btn-add-more').onclick = (e) => {
  e.stopPropagation();
  showPopover(e.currentTarget, [
   { label: '框选截图', hint: state.settings.captureShortcut, onClick: () => post({ type: 'captureArea' }) },
   { label: '粘贴剪贴板图片', hint: 'Ctrl+Alt+V', onClick: () => post({ type: 'pasteClipboard' }) },
   { label: '选择本地照片 / 录音…', onClick: () => post({ type: 'pickFiles' }) },
   { sep: true },
   { label: '记一条便签 / 笔记…', onClick: () => openPromptModal('记一条便签', '输入内容', '', true, (v) => v.trim() && post({ type: 'addNote', text: v, isQuestion: false })) },
   { label: '记一个疑问…', onClick: () => openPromptModal('记一个疑问', '哪里没弄懂？', '', true, (v) => v.trim() && post({ type: 'addNote', text: v, isQuestion: true })) },
   { label: '输入整理要求…', onClick: () => openPromptModal('按要求整理', '例如：总结零级和二级反应半衰期公式', '', true, (v) => v.trim() && post({ type: 'addStudyRequest', text: v })) }
  ]);
 };

 $('btn-course-more').onclick = (e) => {
  e.stopPropagation();
  const l = state.currentLesson; if (!l) return;
  showPopover(e.currentTarget, [
   { label: '新建章节…', onClick: () => openPromptModal('新建章节', '章节名称', '', false, (v) => v.trim() && post({ type: 'createChapter', courseId: l.id, title: v.trim() })) },
   { label: '导出离线 HTML 讲义…', onClick: () => post({ type: 'exportHtml' }) },
   { sep: true },
   { label: '重命名课程…', onClick: () => openPromptModal('重命名课程', '新名称', l.title, false, (v) => v.trim() && post({ type: 'renameCourse', courseId: l.id, title: v.trim() })) },
   { label: '归档当前课程', danger: true, onClick: () => post({ type: 'archiveCourse', courseId: l.id, archived: true }) }
  ]);
 };

 // Delegated click handlers
 document.addEventListener('click', (e) => {
  if (!e.target.closest('#popover-menu') && !e.target.closest('[data-act]') && !e.target.closest('#btn-add-more') && !e.target.closest('#btn-course-more') && !e.target.closest('#ev-move')) {
   hidePopover();
  }

  // Hover mini action buttons in sidebar
  const actBtn = e.target.closest('[data-act]');
  if (actBtn) {
   e.stopPropagation();
   const act = actBtn.dataset.act, cid = actBtn.dataset.cid, chid = actBtn.dataset.chid;
   const course = state.courses.find(c => c.id === cid);
   if (act === 'new-ch') {
    openPromptModal('新建章节', '章节名称', '', false, (v) => v.trim() && post({ type: 'createChapter', courseId: cid, title: v.trim() }));
   } else if (act === 'course-menu' && course) {
    showPopover(actBtn, [
     { label: '重命名…', onClick: () => openPromptModal('重命名课程', '新名称', course.title, false, (v) => v.trim() && post({ type: 'renameCourse', courseId: cid, title: v.trim() })) },
     { label: course.pinned ? '取消置顶' : '置顶课程', onClick: () => post({ type: 'pinCourse', courseId: cid }) },
     { sep: true },
     { label: '归档课程', danger: true, onClick: () => post({ type: 'archiveCourse', courseId: cid, archived: true }) }
    ]);
   } else if (act === 'ch-menu' && course) {
    const ch = course.chapters.find(x => x.id === chid);
    if (ch) showPopover(actBtn, [
     { label: '重命名章节…', onClick: () => openPromptModal('重命名章节', '新名称', ch.title, false, (v) => v.trim() && post({ type: 'renameChapter', courseId: cid, chapterId: chid, title: v.trim() })) },
     { label: ch.pinned ? '取消置顶' : '置顶章节', onClick: () => post({ type: 'pinChapter', courseId: cid, chapterId: chid }) },
     { sep: true },
     { label: '归档章节', danger: true, onClick: () => post({ type: 'archiveChapter', courseId: cid, chapterId: chid, archived: true }) }
    ]);
   }
   return;
  }

  // Nav row selection
  const nav = e.target.closest('.nav-row');
  if (nav) {
   if (Date.now() < suppressNavClickUntil) return;
   freshImgIdx = 0;
   post({ type: 'selectNav', courseId: nav.dataset.navCourse, chapterId: nav.dataset.navChapter || '', pending: nav.dataset.navPending === '1' });
   return;
  }

  // Outline jump
  const jump = e.target.closest('[data-jump-card]');
  if (jump) {
   const cid = jump.dataset.jumpCard;
   post({ type: 'selectCard', cardId: cid });
   const targetEl = document.getElementById('card-' + cid);
   if (targetEl) {
    outlineJumpLockUntil = Date.now() + 380;
    scrollNotesToElement(targetEl, true);
    setOutlineActive('card-' + cid);
   }
   return;
  }

  // Quick dropzone actions
  const quick = e.target.closest('[data-quick]');
  if (quick) {
   const q = quick.dataset.quick;
   if (q === 'capture') post({ type: 'captureArea' });
   else if (q === 'paste') post({ type: 'pasteClipboard' });
   else if (q === 'record') post({ type: 'toggleRecord' });
   else if (q === 'note') openPromptModal('记一条便签', '输入学习记录或随手便签', '', true, (v) => v.trim() && post({ type: 'addNote', text: v, isQuestion: false }));
   return;
  }

  // Fresh card controls
  if (e.target.id === 'btn-fresh-next') {
   const imgs = state.currentLesson ? state.currentLesson.allImages : [];
   if (imgs.length > 1) { freshImgIdx = (freshImgIdx + 1) % imgs.length; renderNotes(); }
   return;
  }
  if (e.target.id === 'btn-dismiss-fresh') { post({ type: 'selectCard', cardId: state.selectedCardId || '' }); return; }

  // Lightbox trigger
  const lb = e.target.closest('[data-lightbox]');
  if (lb) { openLightbox(lb.dataset.lightbox, lb.dataset.evid, lb.dataset.cap); return; }

  // Edit card directly inline in note body
  const editCard = e.target.closest('[data-edit-card]');
  if (editCard) {
   const card = state.currentLesson.cards.find(x => x.id === editCard.dataset.editCard);
   if (card) {
    editingCardId = card.id;
    editingShowQuiz = false;
    renderNotes();
   }
   return;
  }
  const srcBtn = e.target.closest('[data-find-source]');
  if (srcBtn) {
   post({ type: 'selectEvidence', evidenceId: srcBtn.dataset.findSource });
   post({ type: 'setTab', tab: 'inbox' });
   return;
  }

  // Quiz interactions
  const qOpen = e.target.closest('[data-quiz-open]');
  if (qOpen) { quizState[qOpen.dataset.quizOpen] = { revealed: true, selected: -1, submitted: false }; renderNotes(); return; }
  const qClose = e.target.closest('[data-quiz-close]');
  if (qClose) { quizState[qClose.dataset.quizClose] = { revealed: false, selected: -1, submitted: false }; renderNotes(); return; }
  const qPick = e.target.closest('[data-quiz-pick]');
  if (qPick) {
   const id = qPick.dataset.quizPick;
   quizState[id] = { ...(quizState[id] || { revealed: true }), selected: Number(qPick.dataset.idx), submitted: false };
   renderNotes(); return;
  }
  const qSub = e.target.closest('[data-quiz-submit]');
  if (qSub) {
   const id = qSub.dataset.quizSubmit;
   quizState[id] = { ...(quizState[id] || { revealed: true }), submitted: true };
   renderNotes(); return;
  }
  const qGen = e.target.closest('[data-quiz-gen]');
  if (qGen) {
   post({ type: 'generateQuiz', cardId: qGen.dataset.quizGen, preferChoice: qGen.dataset.choice === '1', replace: qGen.dataset.replace === '1' });
   return;
  }

  // Inbox pick & filters
  const evRow = e.target.closest('[data-pick-ev]');
  if (evRow) { post({ type: 'selectEvidence', evidenceId: evRow.dataset.pickEv }); return; }
  const chip = e.target.closest('#inbox-filters .chip[data-kind]');
  if (chip) { inboxKind = chip.dataset.kind; renderInbox(); return; }
 });

 $('btn-trash').onclick = () => post({ type: 'setTrash', value: !state.inTrash });
 $('inbox-search').oninput = (e) => { inboxQuery = e.target.value; renderInbox(); };

 // Lightbox & Modal keyboard shortcuts
 $('lightbox-close').onclick = closeLightbox;
 $('lightbox-open-ext').onclick = () => {
  if (lightboxMeta && lightboxMeta.evid && state.currentLesson)
   post({ type: 'openExternalFile', courseId: state.currentLesson.id, evidenceId: lightboxMeta.evid });
 };
 $('lightbox').onclick = (e) => { if (e.target === $('lightbox') || e.target === $('lightbox-stage')) closeLightbox(); };
 $('modal-backdrop').onclick = (e) => { if (e.target === $('modal-backdrop')) closeModal(); };
 document.addEventListener('keydown', (e) => {
  if (e.key === 'Escape') {
   if (editingCardId) { cancelInlineEdit(); return; }
   closeLightbox(); closeModal(); hidePopover();
  }
  if ((e.ctrlKey || e.metaKey) && e.key.toLowerCase() === 's' && editingCardId) {
   e.preventDefault();
   saveInlineEdit();
  }
 });

 // Independent Font Size Control (A- / 15px / A+)
 function setFontSize(px) {
  bodyFontSize = Math.max(8, Math.min(24, Math.round(px)));
  try { localStorage.setItem('studyleaf.bodyFontSize', String(bodyFontSize)); } catch {}
  document.documentElement.style.setProperty('--body-font-size', bodyFontSize + 'px');
  $('font-reset').textContent = bodyFontSize + 'px';
  if (editingCardId) autoGrowTextarea($('ie-body'));
 }
 setFontSize(bodyFontSize);
 $('font-in').onclick = () => setFontSize(bodyFontSize + 1);
 $('font-out').onclick = () => setFontSize(bodyFontSize - 1);
 $('font-reset').onclick = () => setFontSize(15);

 // Word-like Whole Page Canvas Zoom (scales paper width, cards, images, formulas & typography proportionally)
 function maxFitZoom() {
  const scroller = $('notes-scroll');
  if (!scroller) return 160;
  const usable = Math.max(480, scroller.clientWidth - 68);
  return Math.max(100, Math.min(220, Math.floor((usable / 790) * 100 / 5) * 5));
 }
 function setZoom(z, anchorClientY = null) {
  const scroller = $('notes-scroll');
  const next = Math.max(70, Math.min(220, Math.round(z)));
  let ratio = null, relY = 0;
  const atTop = !scroller || scroller.scrollTop <= 2;
  if (!atTop && scroller.scrollHeight > 0) {
   const rect = scroller.getBoundingClientRect();
   relY = anchorClientY == null ? rect.height * 0.25 : Math.max(0, Math.min(rect.height, anchorClientY - rect.top));
   ratio = (scroller.scrollTop + relY) / scroller.scrollHeight;
  }
  pageZoom = next;
  try { localStorage.setItem('studyleaf.pageZoom', String(pageZoom)); } catch {}
  document.documentElement.style.setProperty('--page-zoom', (pageZoom / 100).toFixed(3));
  $('zoom-reset').textContent = pageZoom + '%';
  if (scroller) {
   requestAnimationFrame(() => {
    scroller.scrollTop = atTop || ratio == null ? 0 : Math.max(0, ratio * scroller.scrollHeight - relY);
   });
  }
 }
 setZoom(pageZoom);
 $('zoom-in').onclick = () => setZoom(pageZoom + 10);
 $('zoom-out').onclick = () => setZoom(pageZoom - 10);
 $('zoom-reset').onclick = () => setZoom(100);
 $('zoom-fit').onclick = () => setZoom(maxFitZoom());
 $('notes-scroll').addEventListener('wheel', (e) => {
  if (!e.ctrlKey) return;
  e.preventDefault();
  setZoom(pageZoom + (e.deltaY < 0 ? 10 : -10), e.clientY);
 }, { passive: false });

 // Left Outline Rail: scroll tracking, click-to-jump, drag-scrubbing, wheel passthrough
 let outlineScrollRaf = 0;
 $('notes-scroll').addEventListener('scroll', () => {
  if (outlineScrollRaf) return;
  outlineScrollRaf = requestAnimationFrame(() => {
   outlineScrollRaf = 0;
   updateOutlineActive();
  });
 }, { passive: true });
 $('note-rail').addEventListener('click', (e) => {
  const btn = e.target.closest('[data-rail-key]');
  if (!btn) return;
  jumpToOutline(btn.dataset.railKey, true);
 });
 function scrubOutlineAt(clientY) {
  const ticks = Array.from($('rail-ticks').querySelectorAll('.rail-tick'));
  if (!ticks.length) return;
  let best = ticks[0], bestDist = Infinity;
  for (const tk of ticks) {
   const r = tk.getBoundingClientRect();
   const d = Math.abs(clientY - (r.top + r.height * 0.5));
   if (d < bestDist) { bestDist = d; best = tk; }
  }
  if (best && best.dataset.railKey && best.dataset.railKey !== outlineActiveKey) {
   jumpToOutline(best.dataset.railKey, false);
  }
 }
 $('rail-ticks').addEventListener('mousedown', (e) => {
  if (e.button !== 0) return;
  outlineScrubbing = true;
  $('note-rail').classList.add('is-open');
  scrubOutlineAt(e.clientY);
 });
 window.addEventListener('mousemove', (e) => {
  if (!outlineScrubbing) return;
  scrubOutlineAt(e.clientY);
 });
 window.addEventListener('mouseup', () => {
  if (!outlineScrubbing) return;
  outlineScrubbing = false;
  $('note-rail').classList.remove('is-open');
 });
 let railWheelAccum = 0;
 let railWheelLastAt = 0;
 let railStepLastAt = 0;
 $('rail-ticks').addEventListener('wheel', (e) => {
  if (e.ctrlKey || !outlineEntries.length) return;
  e.preventDefault();
  e.stopPropagation();
  const now = Date.now();
  if (now - railWheelLastAt > 180 || (railWheelAccum !== 0 && Math.sign(railWheelAccum) !== Math.sign(e.deltaY))) {
   railWheelAccum = 0;
  }
  railWheelLastAt = now;
  const stepThreshold = 48;
  let dir = 0;
  if (Math.abs(e.deltaY) >= stepThreshold) {
   // Standard notched mouse wheel: exactly 1 outline tick per notch
   dir = e.deltaY > 0 ? 1 : -1;
   railWheelAccum = 0;
  } else {
   // Smooth touchpad gesture: accumulate until threshold
   railWheelAccum += e.deltaY;
   if (Math.abs(railWheelAccum) >= stepThreshold) {
    dir = railWheelAccum > 0 ? 1 : -1;
    railWheelAccum -= dir * stepThreshold;
   }
  }
  if (!dir) return;
  const curIdx = Math.max(0, outlineEntries.findIndex(x => x.key === outlineActiveKey));
  const nextIdx = Math.max(0, Math.min(outlineEntries.length - 1, curIdx + dir));
  const rapid = (now - railStepLastAt) < 170;
  railStepLastAt = now;
  if (nextIdx !== curIdx) {
   jumpToOutline(outlineEntries[nextIdx].key, !rapid);
  }
 }, { passive: false });

 // ===== Sidebar Course & Chapter Drag-to-Reorder =====
 let suppressNavClickUntil = 0;
 let treeDrag = null; // { kind:'course'|'chapter', courseId, chapterId, rowEl, title, startX, startY, active, ghostEl, targetEl, targetId, after, autoScrollTimer }

 function clearTreeDropHighlight() {
  if (treeDrag && treeDrag.targetEl) {
   treeDrag.targetEl.classList.remove('drop-before', 'drop-after');
   treeDrag.targetEl = null;
  }
 }
 function endTreeDrag(commit) {
  if (!treeDrag) return;
  const d = treeDrag;
  treeDrag = null;
  if (d.autoScrollTimer) clearInterval(d.autoScrollTimer);
  if (d.targetEl) d.targetEl.classList.remove('drop-before', 'drop-after');
  if (d.rowEl) d.rowEl.classList.remove('is-dragging');
  if (d.ghostEl) d.ghostEl.remove();
  document.body.classList.remove('is-reordering');
  if (d.active) suppressNavClickUntil = Date.now() + 260;
  if (commit && d.active && d.targetId) {
   if (d.kind === 'course' && d.targetId !== d.courseId) {
    post({ type: 'reorderCourse', fromId: d.courseId, toId: d.targetId, after: !!d.after });
   } else if (d.kind === 'chapter' && d.targetId !== d.chapterId) {
    post({ type: 'reorderChapter', courseId: d.courseId, fromId: d.chapterId, toId: d.targetId, after: !!d.after });
   }
  }
 }
 function updateTreeDropTarget(clientX, clientY) {
  if (!treeDrag || !treeDrag.active) return;
  const tree = $('course-tree');
  if (!tree) return;
  const tr = tree.getBoundingClientRect();
  if (clientX < tr.left - 36 || clientX > tr.right + 36 || clientY < tr.top - 24 || clientY > tr.bottom + 24) {
   clearTreeDropHighlight();
   treeDrag.targetId = '';
   return;
  }
  let candidates;
  if (treeDrag.kind === 'course') {
   candidates = Array.from(tree.querySelectorAll('.nav-row:not(.chapter):not(.pending)'));
  } else {
   candidates = Array.from(tree.querySelectorAll(`.nav-row.chapter[data-nav-course="${CSS.escape(treeDrag.courseId)}"]`));
  }
  let bestRow = null, bestDist = Infinity, after = false;
  // First check exact hit row (including mapping a child chapter back to its parent course when dragging courses)
  const hitEl = document.elementFromPoint(clientX, clientY);
  const hitRow = hitEl ? hitEl.closest('.nav-row') : null;
  if (treeDrag.kind === 'course' && hitRow && hitRow.classList.contains('chapter') && hitRow.dataset.navCourse && hitRow.dataset.navCourse !== treeDrag.courseId) {
   const owner = candidates.find(r => r.dataset.navCourse === hitRow.dataset.navCourse);
   if (owner) { bestRow = owner; after = true; }
  }
  if (!bestRow) {
   for (const r of candidates) {
    const id = treeDrag.kind === 'course' ? r.dataset.navCourse : r.dataset.navChapter;
    if (id === (treeDrag.kind === 'course' ? treeDrag.courseId : treeDrag.chapterId)) continue;
    const rect = r.getBoundingClientRect();
    const mid = rect.top + rect.height * 0.5;
    const dist = Math.abs(clientY - mid);
    if (dist < bestDist) {
     bestDist = dist;
     bestRow = r;
     after = clientY >= mid;
    }
   }
  }
  clearTreeDropHighlight();
  if (bestRow) {
   treeDrag.targetEl = bestRow;
   treeDrag.targetId = treeDrag.kind === 'course' ? bestRow.dataset.navCourse : bestRow.dataset.navChapter;
   treeDrag.after = after;
   bestRow.classList.add(after ? 'drop-after' : 'drop-before');
  } else {
   treeDrag.targetId = '';
  }
 }
 $('course-tree').addEventListener('mousedown', (e) => {
  if (e.button !== 0) return;
  if (e.target.closest('.nav-mini-btn') || e.target.closest('.nav-hover-actions')) return;
  const row = e.target.closest('.nav-row');
  if (!row || row.classList.contains('pending')) return;
  const isChapter = row.classList.contains('chapter');
  const courseId = row.dataset.navCourse || '';
  const chapterId = row.dataset.navChapter || '';
  if (!courseId || (isChapter && !chapterId)) return;
  const titleEl = row.querySelector('.nav-title');
  treeDrag = {
   kind: isChapter ? 'chapter' : 'course',
   courseId, chapterId, rowEl: row,
   title: titleEl ? titleEl.textContent.trim() : '',
   startX: e.clientX, startY: e.clientY,
   lastX: e.clientX, lastY: e.clientY,
   active: false, ghostEl: null, targetEl: null, targetId: '', after: false, autoScrollTimer: null
  };
 });
 window.addEventListener('mousemove', (e) => {
  if (!treeDrag) return;
  treeDrag.lastX = e.clientX;
  treeDrag.lastY = e.clientY;
  if (!treeDrag.active) {
   if (Math.hypot(e.clientX - treeDrag.startX, e.clientY - treeDrag.startY) < 5) return;
   treeDrag.active = true;
   treeDrag.rowEl.classList.add('is-dragging');
   document.body.classList.add('is-reordering');
   const g = document.createElement('div');
   g.className = 'drag-ghost';
   g.textContent = (treeDrag.kind === 'chapter' ? '章节 · ' : '课程 · ') + treeDrag.title;
   document.body.appendChild(g);
   treeDrag.ghostEl = g;
   const tree = $('course-tree');
   treeDrag.autoScrollTimer = setInterval(() => {
    if (!treeDrag || !treeDrag.active || !tree) return;
    const r = tree.getBoundingClientRect();
    if (treeDrag.lastY < r.top + 22) { tree.scrollTop -= 8; updateTreeDropTarget(treeDrag.lastX, treeDrag.lastY); }
    else if (treeDrag.lastY > r.bottom - 22) { tree.scrollTop += 8; updateTreeDropTarget(treeDrag.lastX, treeDrag.lastY); }
   }, 24);
  }
  if (treeDrag.ghostEl) {
   treeDrag.ghostEl.style.transform = `translate3d(${Math.round(e.clientX + 14)}px, ${Math.round(e.clientY - 12)}px, 0)`;
  }
  updateTreeDropTarget(e.clientX, e.clientY);
 });
 window.addEventListener('mouseup', () => {
  if (treeDrag) endTreeDrag(true);
 });
 document.addEventListener('keydown', (e) => {
  if (e.key === 'Escape' && treeDrag) endTreeDrag(false);
 });

 // Drag & Drop external files into WebView2 using CoreWebView2File AdditionalObjects
 let dragDepth = 0;
 document.addEventListener('dragenter', (e) => {
  e.preventDefault(); dragDepth++;
  $('drop-overlay-target').textContent = '目标位置：' + (state ? state.captureLocation : '当前课程');
  $('drop-overlay').classList.remove('hidden');
 });
 document.addEventListener('dragover', (e) => { e.preventDefault(); e.dataTransfer.dropEffect = 'copy'; });
 document.addEventListener('dragleave', (e) => {
  e.preventDefault(); dragDepth = Math.max(0, dragDepth - 1);
  if (dragDepth === 0) $('drop-overlay').classList.add('hidden');
 });
 document.addEventListener('drop', (e) => {
  e.preventDefault(); dragDepth = 0; $('drop-overlay').classList.add('hidden');
  const files = e.dataTransfer && e.dataTransfer.files ? Array.from(e.dataTransfer.files) : [];
  if (files.length > 0) {
   postWithFiles({ type: 'dropFiles' }, files);
   return;
  }
  const text = e.dataTransfer && e.dataTransfer.getData('text/plain');
  if (text && text.trim()) post({ type: 'addNote', text: text.trim(), isQuestion: false });
 });

 // Paste image directly in window
 document.addEventListener('paste', (e) => {
  const tag = document.activeElement && document.activeElement.tagName;
  if (tag === 'INPUT' || tag === 'TEXTAREA') return;
  post({ type: 'pasteClipboard' });
 });

 // Receive state from C# host
 if (host) {
  host.addEventListener('message', (ev) => {
   const msg = ev.data;
   if (msg && msg.type === 'state') {
    state = msg.payload;
    renderAll();
   }
  });
  post({ type: 'ready' });
 }
})();
