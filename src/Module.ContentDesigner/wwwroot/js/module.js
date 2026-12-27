// ContentDesigner's browser helpers, loaded by the module host while the module is active (js/module.js is the entry
// script modules get without declaring Scripts).
//
// contentDesigner.fullscreen: the studio's "Full screen" button. It puts the whole page in the browser's full screen
// (not only the studio), so menus, popovers and dialogs, which render at the end of <body>, stay visible.

const fullscreen = {
  /** Whether the page is in full screen now. */
  isOn: () => document.fullscreenElement != null,

  /** Enters or leaves full screen; answers the new state. */
  async toggle() {
    if (document.fullscreenElement) await document.exitFullscreen();
    else await document.documentElement.requestFullscreen({ navigationUI: 'hide' });
    return document.fullscreenElement != null;
  },

  /**
   * Tells .NET (OnFullscreenChanged(bool)) when full screen starts or ends, also by Esc or the browser's own controls.
   * Answers a handle whose dispose() stops it.
   */
  watch(dotnet) {
    const changed = () => dotnet.invokeMethodAsync('OnFullscreenChanged', document.fullscreenElement != null).catch(() => { });
    document.addEventListener('fullscreenchange', changed);
    return { dispose: () => document.removeEventListener('fullscreenchange', changed) };
  },
};

// contentDesigner.focusValue: a finding's "go to" (the SEO panel) focuses the value's input in Properties, by its id.
/** Scrolls the element into view and focuses it; answers whether it was there. */
function focusValue(id) {
  const element = document.getElementById(id);
  if (!element) return false;
  element.scrollIntoView({ block: 'center', behavior: 'smooth' });
  element.focus({ preventScroll: true });
  return true;
}

// contentDesigner.toolbar: the canvas toolbar (SEO rollout wave 7a). attach(host, dotnet) answers a handle:
//  - place(id, node): puts the toolbar ([data-cd-toolbar] in host) above the selected block (its [data-block-id]) or the
//    node inside it ([data-df-id]), below it near the host's top edge, kept inside the host; again on scroll and resize.
//  - a click inside a block tells .NET which node of its display was under the pointer:
//    OnNodePicked(blockId, nodeId | null, role | null, property | null). The role is the node's SEO role (data-df-role),
//    or one a node inside it has, so a container holding the title is never hidden.
//  - mousedown on a toolbar button keeps the canvas's selection (the button does not take it).
//  - the code button on rich text a display shows (StudioHtmlCode, [data-cd-html-toggle]) switches it between the
//    formatted view and its read-only HTML, and never reaches the canvas (no selection, drag or in-place edit).
//  - mark(parts): makes the blocks inside another selectable. DynamicFields' renderer writes no id on a child, so each
//    one carries its node id in data-mb-keyword-link-xl (NestedBlocks.cs); its element gets data-block-id, and the
//    element of its one plain text (key) too, with data-has-text, so MudCanvas edits that text in place. Again when the
//    display renders anew. A top-level block shown through a display names its text's key in data-cd-text instead, and
//    its value's element is stamped the same way. While such an element is edited, nothing around it is draggable.
//  - Enter or F2 on the canvas (not in a field, a button or text being edited) activates the selection, as a
//    double-click does (E2): .NET's OnActivate() opens its values' editor, or answers the block id of a text to edit in
//    place, which gets a double-click here so MudCanvas starts its editor.
const escape = (text) => (globalThis.CSS?.escape ? CSS.escape(text) : String(text).replace(/["\\]/g, '\\$&'));

function attachToolbar(host, dotnet) {
  let last = { id: null, node: null };
  const bar = () => host.querySelector('[data-cd-toolbar]');
  let parts = [];

  const NESTED = 'data-mb-keyword-link-xl';
  const STAMPS = ['data-block-id', 'data-block-type', 'data-block-label', 'data-has-text', 'data-edit-key', 'data-cd-nested', 'data-cd-value'];

  function stamp(element, wanted) {
    for (const name of STAMPS) {
      const value = wanted?.[name];
      if (value === undefined) element.removeAttribute(name);
      else if (element.getAttribute(name) !== value) element.setAttribute(name, value);
    }
    // Never dragged itself: MudCanvas leaves an element that says so, and a drag takes the block that holds it.
    if (wanted && !element.isContentEditable) element.setAttribute('draggable', 'false');
  }

  /** The element of a block's one plain text: its own (not a child block's), holding nothing but the whole text. */
  function textOf(block, key) {
    const found = [...block.querySelectorAll(`[data-df-property="${escape(key)}"]`)]
      .find((e) => e.parentElement.closest(`[${NESTED}], [data-cd-text]`) === block);
    // A display may cut a text to some lines (data-mb-lines): editing what shows would save the cut text.
    return found && !found.hasAttribute('data-mb-lines') && found.childNodes.length === 1 && found.firstChild.nodeType === 3 ? found : null;
  }

  const valueOf = (attributes, key) => ({ ...attributes, 'data-cd-value': 'true', 'data-has-text': 'true', 'data-edit-key': key });

  function stampAll() {
    // Not while a text is edited in place: its element must keep what MudCanvas reads from it.
    if (host.querySelector('[contenteditable]:not(input):not(textarea)')) return;
    const wanted = new Map();
    for (const part of parts) {
      const block = host.querySelector(`[${NESTED}="${escape(part.node)}"]`);
      if (!block) continue;
      const attributes = { 'data-block-id': part.id, 'data-block-type': part.type, 'data-block-label': part.label };
      wanted.set(block, { ...attributes, 'data-cd-nested': 'true' });
      const text = part.key ? textOf(block, part.key) : null;
      if (text) wanted.set(text, valueOf(attributes, part.key));
    }
    // A top-level block shown through a display (DisplayBlock): its wrapper keeps its own attributes, never data-has-text.
    for (const block of host.querySelectorAll('[data-cd-text]')) {
      const text = textOf(block, block.dataset.cdText);
      if (!text) continue;
      const { blockId, blockType, blockLabel } = block.dataset;
      wanted.set(text, valueOf({ 'data-block-id': blockId, 'data-block-type': blockType, 'data-block-label': blockLabel }, block.dataset.cdText));
      // MudCanvas marks the block under the pointer draggable, which is the value's element here: the wrapper too.
      if (!block.hasAttribute('draggable')) block.setAttribute('draggable', 'true');
    }
    for (const element of host.querySelectorAll('[data-cd-nested], [data-cd-value]')) {
      if (!wanted.has(element)) stamp(element, null);
    }
    for (const [element, attributes] of wanted) stamp(element, attributes);
  }

  const rendered = new MutationObserver(stampAll);
  rendered.observe(host, { subtree: true, childList: true, attributes: true, attributeFilter: [NESTED, 'data-df-property', 'data-cd-text'] });

  // A draggable element around a text being edited would be dragged instead of selecting words in it.
  let undragged = [];
  function onFocusIn(e) {
    if (!e.target.matches?.('[data-cd-value][contenteditable]')) return;
    for (let at = e.target.parentElement; at && at !== host; at = at.parentElement) {
      if (at.getAttribute('draggable') !== 'true') continue;
      at.removeAttribute('draggable');
      undragged.push(at);
    }
  }
  function onFocusOut() {
    for (const element of undragged) element.setAttribute('draggable', 'true');
    undragged = [];
  }

  function mark(list) {
    parts = list ?? [];
    stampAll();
  }

  function place(id, node) {
    last = { id, node };
    const toolbar = bar();
    if (!toolbar) return;
    const block = id ? host.querySelector(`[data-block-id="${escape(id)}"]`) : null;
    const target = block && node ? block.querySelector(`[data-df-id="${escape(node)}"]`) ?? block : block;
    if (!target) { toolbar.style.visibility = 'hidden'; return; }
    const area = host.getBoundingClientRect();
    const rect = target.getBoundingClientRect();
    const height = toolbar.offsetHeight;
    let top = rect.top - area.top - height - 6;
    if (top < 0) top = rect.bottom - area.top + 6;
    const left = Math.max(0, Math.min(rect.left - area.left, area.width - toolbar.offsetWidth));
    toolbar.style.top = `${Math.round(top + host.scrollTop)}px`;
    toolbar.style.left = `${Math.round(left)}px`;
    toolbar.style.visibility = 'visible';
  }

  const again = () => place(last.id, last.node);

  // The code button on rich text a display shows (StudioHtmlCode): the display's markup, so switched here. It never
  // selects, drags or edits the block under it.
  const codeToggle = (e) => {
    const button = e.target.closest?.('[data-cd-html-toggle]');
    if (!button || !host.contains(button)) return null;
    e.stopPropagation();
    return button;
  };

  function toggleCode(button) {
    const box = button.closest('[data-cd-html]');
    const code = box.dataset.cdHtml !== 'code';
    box.dataset.cdHtml = code ? 'code' : 'view';
    box.querySelector(':scope > .cd-html__view').hidden = code;
    box.querySelector(':scope > .cd-html__code').hidden = !code;
    const label = code ? button.dataset.hide : button.dataset.show;
    button.setAttribute('aria-pressed', code ? 'true' : 'false');
    button.setAttribute('title', label);
    button.setAttribute('aria-label', label);
  }

  function onDblClick(e) {
    if (codeToggle(e)) e.preventDefault();
  }

  function onClick(e) {
    const button = codeToggle(e);
    if (button) { e.preventDefault(); toggleCode(button); return; }
    if (e.target.closest('[data-cd-toolbar]')) return;
    let block = e.target.closest('[data-block-id]');
    // A value's element stands for its block: the nodes picked are the block's.
    if (block?.hasAttribute('data-cd-value')) block = block.parentElement.closest('[data-block-id]') ?? block;
    if (!block || !host.contains(block)) return;
    const found = e.target.closest('[data-df-id]');
    const node = found && block.contains(found) ? found : null;
    const role = node ? (node.dataset.dfRole ?? node.querySelector('[data-df-role]')?.dataset.dfRole ?? null) : null;
    const property = node ? (node.dataset.dfProperty ?? null) : null;
    dotnet.invokeMethodAsync('OnNodePicked', block.dataset.blockId, node?.dataset.dfId ?? null, role, property).catch(() => { });
  }

  function onKeyDown(e) {
    if ((e.key !== 'Enter' && e.key !== 'F2') || e.altKey || e.ctrlKey || e.metaKey || e.shiftKey || e.repeat) return;
    const target = e.target;
    if (target?.isContentEditable || target?.closest?.('input, textarea, select, button, a[href], [data-cd-toolbar]')) return;
    e.preventDefault();
    dotnet.invokeMethodAsync('OnActivate').then((id) => {
      const block = id ? host.querySelector(`[data-block-id="${escape(id)}"][data-has-text="true"]`) : null;
      block?.dispatchEvent(new MouseEvent('dblclick', { bubbles: true, cancelable: true, view: window }));
    }).catch(() => { });
  }

  function onMouseDown(e) {
    if (codeToggle(e)) return;
    if (e.target.closest('[data-cd-toolbar] button')) e.preventDefault();
  }

  host.addEventListener('click', onClick, true);
  host.addEventListener('mousedown', onMouseDown, true);
  host.addEventListener('dblclick', onDblClick, true);
  host.addEventListener('keydown', onKeyDown);
  host.addEventListener('focusin', onFocusIn);
  host.addEventListener('focusout', onFocusOut);
  host.addEventListener('scroll', again, true);
  window.addEventListener('resize', again);
  return {
    place,
    mark,
    dispose() {
      rendered.disconnect();
      host.removeEventListener('click', onClick, true);
      host.removeEventListener('mousedown', onMouseDown, true);
      host.removeEventListener('dblclick', onDblClick, true);
      host.removeEventListener('keydown', onKeyDown);
      host.removeEventListener('focusin', onFocusIn);
      host.removeEventListener('focusout', onFocusOut);
      host.removeEventListener('scroll', again, true);
      window.removeEventListener('resize', again);
    },
  };
}

const toolbar = { attach: attachToolbar };

// contentDesigner.mountPanel(element, contribution, contextKey): mounts another module's dock panel inline, with the
// host's generic root component (mb-module-panel), and answers a handle to dispose it. E3 hosts DynamicFields' node
// editor in Properties this way; the panel reads its context value from the page context (contextKey).
async function mountPanel(element, contribution, contextKey) {
  const component = await globalThis.Blazor.rootComponents.add(element, 'mb-module-panel', { contribution, contextKey });
  return {
    dispose() {
      try { component.dispose(); } catch { /* already gone with the page */ }
    },
  };
}

// contentDesigner.cards.observe(list, dotnet): the Templates pane's lazy previews. Tells the pane (OnCardsVisible) which
// cards ([data-card-id]) came into view, keeps the active option in view, and keeps the listbox's own keys (arrows,
// Home, End, Enter) from scrolling the page. refresh() picks up cards added since; dispose() stops it.
function observeCards(list, dotnet) {
  const seen = new WeakSet();
  const observer = new IntersectionObserver((entries) => {
    const ids = entries.filter((e) => e.isIntersecting).map((e) => e.target.dataset.cardId).filter(Boolean);
    ids.forEach((id) => { const card = list.querySelector(`[data-card-id="${escape(id)}"]`); if (card) observer.unobserve(card); });
    if (ids.length) dotnet.invokeMethodAsync('OnCardsVisible', ids).catch(() => { /* the pane is gone */ });
  }, { root: list, rootMargin: '200px 0px' });
  const keys = (event) => {
    if (['ArrowDown', 'ArrowUp', 'ArrowLeft', 'ArrowRight', 'Home', 'End', 'Enter'].includes(event.key)) event.preventDefault();
  };
  list.addEventListener('keydown', keys);
  let active = null;
  const refresh = () => {
    list.querySelectorAll('[data-card-id]').forEach((card) => {
      if (!seen.has(card)) { seen.add(card); observer.observe(card); }
    });
    // Only when the active card changed (the keys moved it): a render must not pull back a list the user scrolled.
    const current = list.getAttribute('aria-activedescendant');
    if (current && current !== active) document.getElementById(current)?.scrollIntoView({ block: 'nearest' });
    active = current;
  };
  refresh();
  return {
    refresh,
    dispose() {
      observer.disconnect();
      list.removeEventListener('keydown', keys);
    },
  };
}

const cards = { observe: observeCards };

// contentDesigner.viewTabs: the view tabs (ViewTabs.razor). reveal(strip) scrolls the active tab into view in the sideways
// scrolling strip (nearest, so the page itself does not move). place(menu) puts a tab's command menu under the chevron of
// the tab its data-anchor names: aligned to the tab's start edge (right in RTL, left in LTR), kept inside the window, and
// above the tab when there is no room below. The menu is a child of the (not scrolling) .cd-viewtabs, so the strip does not clip it.
const viewTabs = {
  reveal(strip) {
    strip?.querySelector('.cd-views__item.is-active')?.scrollIntoView({ block: 'nearest', inline: 'nearest' });
  },
  place(menu) {
    const host = menu?.offsetParent ?? menu?.parentElement;
    const anchor = [...(host?.querySelectorAll('.cd-views__tab') ?? [])].find((t) => t.dataset.view === menu.dataset.anchor)?.closest('.cd-views__item');
    if (!host || !anchor) return;
    const margin = 4;
    const area = host.getBoundingClientRect();
    const item = anchor.getBoundingClientRect();
    const width = menu.offsetWidth;
    const height = menu.offsetHeight;
    const rtl = getComputedStyle(menu).direction === 'rtl';
    let left = rtl ? item.right - width : item.left;
    left = Math.max(margin, Math.min(left, document.documentElement.clientWidth - width - margin));
    let top = item.bottom + margin;
    if (top + height > document.documentElement.clientHeight - margin && item.top - margin - height >= margin) top = item.top - margin - height;
    menu.style.insetInlineStart = 'auto';
    menu.style.insetInlineEnd = 'auto';
    menu.style.insetBlockStart = 'auto';
    menu.style.left = `${Math.round(left - area.left)}px`;
    menu.style.top = `${Math.round(top - area.top)}px`;
  },
};

// contentDesigner.shell: the new studio's keys and width. attach(root, dotnet) answers a handle whose dispose() stops it.
//  - Ctrl+K (Cmd+K) opens the command search, Alt+1…4 pick the workspace, Alt+0 resets the layout, F8 is the next problem. The
//    keys are matched by their physical key (e.code), so they work on an Arabic keyboard too, and the browser's own use of
//    Ctrl+K (its search box) is prevented while the studio is open. Plain typing in a field is never taken.
//  - The root's width goes to .NET (OnShellWidth), so the toolbar shows or hides its labels and folds its groups.
const shell = {
  measure(root) { return Math.round(root.getBoundingClientRect().width); },
  attach(root, dotnet) {
    const send = (name) => dotnet.invokeMethodAsync('OnShortcut', name).catch(() => { });
    const onKey = (e) => {
      if (e.defaultPrevented) return;
      const code = e.code;
      if ((e.ctrlKey || e.metaKey) && !e.altKey && !e.shiftKey && code === 'KeyK') { e.preventDefault(); send('palette'); return; }
      if (e.altKey && !e.ctrlKey && !e.metaKey && !e.shiftKey) {
        const digit = /^(?:Digit|Numpad)([0-4])$/.exec(code)?.[1];
        if (digit === '0') { e.preventDefault(); send('reset'); return; }
        if (digit) { e.preventDefault(); send(`workspace:${digit}`); return; }
      }
      if (code === 'F8' && !e.ctrlKey && !e.altKey && !e.metaKey && !e.shiftKey) { e.preventDefault(); send('next-problem'); }
    };
    document.addEventListener('keydown', onKey);
    const width = () => dotnet.invokeMethodAsync('OnShellWidth', Math.round(root.getBoundingClientRect().width)).catch(() => { });
    const observer = typeof ResizeObserver === 'function' ? new ResizeObserver(width) : null;
    observer?.observe(root);
    width();
    return { dispose: () => { document.removeEventListener('keydown', onKey); observer?.disconnect(); } };
  },
};

// contentDesigner.formatBar: the Writer's floating format bar (Studio layout plan, S4). attach(host, bar, dotnet) shows the bar
//  ([data-cd-formatbar] in host) above words selected inside a content of the canvas and answers a handle whose dispose()
//  stops it. The bar is placed in the host's coordinates from the selection's rectangle and kept inside the host on both sides, so
//  it works right to left. .NET learns which content holds the selection (OnFormatSelection(contentId|null, valueKey|null)); the
//  bar's buttons keep the selection (mousedown does not take the focus).
const formatBar = {
  attach(hostRef, bar, dotnet) {
    // The element reference the component passes is not set yet when its child first renders: the bar finds its own host.
    const host = hostRef?.querySelector ? hostRef : bar.closest('.cd-designer');
    if (!host) return { dispose() { }, apply: () => null };
    let last = null;
    let frame = 0;
    // The canvas makes a block draggable and its text unselectable (MudCanvas). The Writer's words must be selectable, and a
    // writer without the structure right cannot move blocks anyway: pressing on a content's text takes the drag off the block
    // until the selection is gone again (S8: the bar never appeared because no word could be selected).
    const unlocked = [];
    let pressed = false;
    const lock = () => { while (unlocked.length) { const u = unlocked.pop(); if (u.drag) u.el.draggable = true; u.el.style.userSelect = u.us; } };
    const onDown = (e) => {
      if (e.button !== 0 || e.ctrlKey || e.metaKey || e.shiftKey || e.altKey) return;
      const t = e.target?.nodeType === 1 ? e.target : e.target?.parentElement;
      if (!t || !t.closest('.cd-canvas') || !t.closest('[data-block-id^="content:"]') || t.closest('[data-cd-toolbar], [data-cd-formatbar], button, input, select, textarea, a')) return;
      pressed = true;
      for (let el = t; el && !el.classList.contains('cd-canvas'); el = el.parentElement) {
        if (el.draggable || getComputedStyle(el).userSelect === 'none') {
          unlocked.push({ el, drag: el.draggable, us: el.style.userSelect });
          if (el.draggable) el.draggable = false;
          el.style.userSelect = 'text';
        }
      }
    };
    const onUp = () => { pressed = false; if (document.getSelection()?.isCollapsed !== false) lock(); };
    host.addEventListener('mousedown', onDown, true);
    document.addEventListener('mouseup', onUp, true);
    const report = (id, key) => {
      const sig = `${id}|${key}`;
      if (sig === last) return;
      last = sig;
      dotnet.invokeMethodAsync('OnFormatSelection', id, key).catch(() => { });
    };
    const hide = () => { bar.hidden = true; report(null, null); if (!pressed) lock(); };
    const update = () => {
      frame = 0;
      const sel = document.getSelection();
      if (!sel || sel.isCollapsed || sel.rangeCount === 0) return hide();
      const range = sel.getRangeAt(0);
      const anchor = range.commonAncestorContainer.nodeType === 1 ? range.commonAncestorContainer : range.commonAncestorContainer.parentElement;
      const canvas = host.querySelector('.cd-canvas');
      if (!anchor || !canvas || !canvas.contains(anchor)) return hide();
      const block = anchor.closest('[data-block-id^="content:"]');
      if (!block || bar.contains(anchor)) return hide();
      const rect = range.getBoundingClientRect();
      if (rect.width === 0 && rect.height === 0) return hide();
      const area = host.getBoundingClientRect();
      bar.hidden = false;
      const width = bar.offsetWidth;
      const height = bar.offsetHeight;
      const margin = 6;
      let left = rect.left + rect.width / 2 - width / 2;
      left = Math.max(area.left + margin, Math.min(left, area.right - width - margin));
      let top = rect.top - height - margin;
      if (top < area.top + margin) top = rect.bottom + margin;
      bar.style.insetInlineStart = 'auto';
      bar.style.left = `${Math.round(left - area.left)}px`;
      bar.style.top = `${Math.round(top - area.top)}px`;
      report(block.getAttribute('data-block-id').slice('content:'.length), anchor.closest('[data-edit-key]')?.getAttribute('data-edit-key') ?? null);
    };
    const onChange = () => { if (!frame) frame = requestAnimationFrame(update); };
    document.addEventListener('selectionchange', onChange);
    return {
      dispose: () => { document.removeEventListener('selectionchange', onChange); host.removeEventListener('mousedown', onDown, true); document.removeEventListener('mouseup', onUp, true); lock(); if (frame) cancelAnimationFrame(frame); },
      // The saved value renders anew and the selection goes with it: the bar goes too (no selection change event says so).
      apply: (command, html) => { const answer = applyFormat(command, html); if (answer !== null) hide(); return answer; },
    };
  },
};

// applyFormat(command, html): applies bold, italic, h2, h3 or list to the words selected in the canvas, on the content's stored
//  HTML (S8). The selection is tied to the HTML by its text: the characters (not counting white space) before it in the content
//  block. When the block's text is not the stored value's text (other values, a template), or the command cannot be applied, the
//  answer is null and the studio opens the rich text editor instead. The answer is the new HTML (the same when nothing changes).
//  Content's sanitizer decides what is kept on save.
function applyFormat(command, html) {
  const sel = document.getSelection();
  if (!sel || sel.isCollapsed || sel.rangeCount === 0) return null;
  const range = sel.getRangeAt(0);
  const origin = range.commonAncestorContainer.nodeType === 1 ? range.commonAncestorContainer : range.commonAncestorContainer.parentElement;
  const block = origin?.closest('[data-block-id^="content:"]');
  if (!block) return null;
  const nws = (text) => text.replace(/\s/g, '');
  const doc = new DOMParser().parseFromString(`<body>${html}</body>`, 'text/html');
  const body = doc.body;
  // The block's own words: the read-only HTML view the canvas keeps next to rich text (StudioHtmlCode) is not part of them.
  const own = (node) => !node.parentElement?.closest('.cd-html__code, [data-cd-html-toggle]');
  const textNodes = [];
  for (const walker = document.createTreeWalker(block, NodeFilter.SHOW_TEXT); walker.nextNode();) if (own(walker.currentNode)) textNodes.push(walker.currentNode);
  if (nws(textNodes.map((n) => n.data).join('')) !== nws(body.textContent ?? '')) return null;
  // Characters before the selection and in it, white space not counted, over the block's own words.
  let start = 0;
  let length = 0;
  const startAt = range.startContainer;
  const endAt = range.endContainer;
  for (const node of textNodes) {
    const text = node.data;
    const before = node !== startAt && !!(node.compareDocumentPosition(startAt) & Node.DOCUMENT_POSITION_FOLLOWING); // node comes before the start
    const after = node !== endAt && !!(node.compareDocumentPosition(endAt) & Node.DOCUMENT_POSITION_PRECEDING); // node comes after the end
    if (before) start += nws(text).length;
    else if (!after) {
      const from = node === startAt ? range.startOffset : 0;
      const to = node === endAt ? range.endOffset : text.length;
      start += nws(text.slice(0, from)).length;
      length += nws(text.slice(from, to)).length;
    }
  }
  if (length === 0) return null;
  // The range in the parsed copy.
  const walker = doc.createTreeWalker(body, NodeFilter.SHOW_TEXT);
  let seen = 0;
  const target = doc.createRange();
  let from = false;
  let to = false;
  for (let node = walker.nextNode(); node && !to; node = walker.nextNode()) {
    const text = node.data;
    for (let i = 0; i <= text.length; i++) {
      if (i < text.length && /\s/.test(text[i])) continue;
      if (!from && seen === start && i < text.length) { target.setStart(node, i); from = true; }
      if (from && seen === start + length) { target.setEnd(node, i); to = true; break; }
      if (i < text.length) seen++;
    }
  }
  if (!from || !to) return null;
  const inside = (node, names) => { for (let n = node; n && n !== body; n = n.parentElement) if (names.includes(n.nodeName)) return true; return false; };
  const topOf = (node) => { let n = node.nodeType === 1 ? node : node.parentElement; while (n && n.parentElement !== body) n = n.parentElement; return n; };
  switch (command) {
    case 'bold':
    case 'italic': {
      const names = command === 'bold' ? ['STRONG', 'B'] : ['EM', 'I'];
      if (inside(target.commonAncestorContainer, names)) return html; // already so
      const wrap = doc.createElement(command === 'bold' ? 'strong' : 'em');
      wrap.appendChild(target.extractContents());
      target.insertNode(wrap);
      break;
    }
    case 'h2':
    case 'h3': {
      const top = topOf(target.startContainer);
      if (!top || !['P', 'H2', 'H3', 'H4'].includes(top.nodeName) || top !== topOf(target.endContainer)) return null;
      const name = command.toUpperCase();
      if (top.nodeName === name) return html;
      const heading = doc.createElement(command);
      heading.innerHTML = top.innerHTML;
      top.replaceWith(heading);
      break;
    }
    case 'list': {
      const top = topOf(target.startContainer);
      if (!top || !['P', 'H2', 'H3', 'H4'].includes(top.nodeName) || top !== topOf(target.endContainer)) return null;
      const list = doc.createElement('ul');
      const item = doc.createElement('li');
      item.innerHTML = top.innerHTML;
      list.appendChild(item);
      top.replaceWith(list);
      break;
    }
    default:
      return null;
  }
  return body.innerHTML;
}

// contentDesigner.jsonDiagram: a node picked in the diagram selects its text in the code view. The viewer says where the
// node is in its text (locate); the code view must still hold that same text, or the offsets would point elsewhere.
const jsonDiagram = {
  /** Selects the node's text in the Monaco handle; answers whether it did. */
  jump(viewer, code, path) {
    if (!viewer || !code || typeof code.select !== 'function') return false;
    const range = viewer.locate(path);
    if (!range || viewer.getText() !== code.getValue()) return false;
    code.select(range.start, range.end);
    return true;
  },
};

export default function init() {
  globalThis.contentDesigner = Object.assign(globalThis.contentDesigner ?? {}, { fullscreen, focusValue, toolbar, mountPanel, cards, viewTabs, shell, formatBar, jsonDiagram });
  return {
    dispose() {
      if (globalThis.contentDesigner?.fullscreen === fullscreen) delete globalThis.contentDesigner.fullscreen;
      if (globalThis.contentDesigner?.focusValue === focusValue) delete globalThis.contentDesigner.focusValue;
      if (globalThis.contentDesigner?.toolbar === toolbar) delete globalThis.contentDesigner.toolbar;
      if (globalThis.contentDesigner?.mountPanel === mountPanel) delete globalThis.contentDesigner.mountPanel;
      if (globalThis.contentDesigner?.cards === cards) delete globalThis.contentDesigner.cards;
      if (globalThis.contentDesigner?.viewTabs === viewTabs) delete globalThis.contentDesigner.viewTabs;
      if (globalThis.contentDesigner?.shell === shell) delete globalThis.contentDesigner.shell;
      if (globalThis.contentDesigner?.formatBar === formatBar) delete globalThis.contentDesigner.formatBar;
      if (globalThis.contentDesigner?.jsonDiagram === jsonDiagram) delete globalThis.contentDesigner.jsonDiagram;
    },
  };
}
