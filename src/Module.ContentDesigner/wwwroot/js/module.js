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
//  - selecting words inside a value (a [data-df-property] element) tells .NET the value, the range of its text (as
//    textContent counts) and the words: OnTextSelected(blockId, property, start, end, text); a selection gone: nulls.
//  - mousedown on a toolbar button keeps the canvas's selection (the button does not take it).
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
  let reported = null;
  let timer = 0;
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

  function onClick(e) {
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
    if (e.target.closest('[data-cd-toolbar] button')) e.preventDefault();
  }

  function selectionNow() {
    const selection = document.getSelection();
    if (!selection || selection.rangeCount === 0 || selection.isCollapsed) return null;
    const range = selection.getRangeAt(0);
    const start = range.startContainer.nodeType === 1 ? range.startContainer : range.startContainer.parentElement;
    const value = start?.closest('[data-df-property]');
    if (!value || !host.contains(value) || !value.contains(range.endContainer)) return null;
    const block = value.closest('[data-block-id]');
    if (!block) return null;
    const before = document.createRange();
    before.selectNodeContents(value);
    before.setEnd(range.startContainer, range.startOffset);
    const text = range.toString();
    const at = before.toString().length;
    return { id: block.dataset.blockId, property: value.dataset.dfProperty, start: at, end: at + text.length, text };
  }

  function onSelection() {
    clearTimeout(timer);
    timer = setTimeout(() => {
      // Typing a link address in the toolbar moves the selection there: the words stay chosen.
      if (document.activeElement?.closest?.('[data-cd-toolbar]')) return;
      const now = selectionNow();
      const key = now ? `${now.id}|${now.property}|${now.start}|${now.end}` : null;
      if (key === reported) return;
      reported = key;
      dotnet.invokeMethodAsync('OnTextSelected', now?.id ?? null, now?.property ?? null, now?.start ?? 0, now?.end ?? 0, now?.text ?? null)
        .catch(() => { });
    }, 150);
  }

  host.addEventListener('click', onClick, true);
  host.addEventListener('mousedown', onMouseDown, true);
  host.addEventListener('keydown', onKeyDown);
  host.addEventListener('focusin', onFocusIn);
  host.addEventListener('focusout', onFocusOut);
  host.addEventListener('scroll', again, true);
  window.addEventListener('resize', again);
  document.addEventListener('selectionchange', onSelection);
  return {
    place,
    mark,
    dispose() {
      clearTimeout(timer);
      rendered.disconnect();
      host.removeEventListener('click', onClick, true);
      host.removeEventListener('mousedown', onMouseDown, true);
      host.removeEventListener('keydown', onKeyDown);
      host.removeEventListener('focusin', onFocusIn);
      host.removeEventListener('focusout', onFocusOut);
      host.removeEventListener('scroll', again, true);
      window.removeEventListener('resize', again);
      document.removeEventListener('selectionchange', onSelection);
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

// contentDesigner.download: a design's export (X1) saved as a file, from text the page already holds.
function download(name, text) {
  const url = URL.createObjectURL(new Blob([text], { type: 'application/json' }));
  const link = document.createElement('a');
  link.href = url;
  link.download = name;
  document.body.append(link);
  link.click();
  link.remove();
  setTimeout(() => URL.revokeObjectURL(url), 1000);
}

export default function init() {
  globalThis.contentDesigner = Object.assign(globalThis.contentDesigner ?? {}, { fullscreen, focusValue, toolbar, mountPanel, download });
  return {
    dispose() {
      if (globalThis.contentDesigner?.fullscreen === fullscreen) delete globalThis.contentDesigner.fullscreen;
      if (globalThis.contentDesigner?.focusValue === focusValue) delete globalThis.contentDesigner.focusValue;
      if (globalThis.contentDesigner?.toolbar === toolbar) delete globalThis.contentDesigner.toolbar;
      if (globalThis.contentDesigner?.mountPanel === mountPanel) delete globalThis.contentDesigner.mountPanel;
      if (globalThis.contentDesigner?.download === download) delete globalThis.contentDesigner.download;
    },
  };
}
