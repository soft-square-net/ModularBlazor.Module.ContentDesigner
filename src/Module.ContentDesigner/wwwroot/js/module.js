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

export default function init() {
  globalThis.contentDesigner = Object.assign(globalThis.contentDesigner ?? {}, { fullscreen });
  return {
    dispose() {
      if (globalThis.contentDesigner?.fullscreen === fullscreen) delete globalThis.contentDesigner.fullscreen;
    },
  };
}
