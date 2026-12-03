window.CircuitShortcuts = (() => {
  let dotNetRef = null;
  let handler = null;

  function isTextInput(el) {
    if (!el) return false;
    const tag = (el.tagName || "").toLowerCase();
    return tag === "input" || tag === "textarea" || el.isContentEditable;
  }

  return {
    attach(ref) {
      this.detach();
      dotNetRef = ref;
      handler = (e) => {
        if (isTextInput(e.target)) return;
        const key = e.key.toLowerCase();

        if ((e.ctrlKey || e.metaKey) && key === "z" && !e.shiftKey) {
          e.preventDefault();
          dotNetRef?.invokeMethodAsync("OnShortcut", "undo");
          return;
        }
        if ((e.ctrlKey || e.metaKey) && (key === "y" || (key === "z" && e.shiftKey))) {
          e.preventDefault();
          dotNetRef?.invokeMethodAsync("OnShortcut", "redo");
          return;
        }
        if ((e.ctrlKey || e.metaKey) && key === "s") {
          e.preventDefault();
          dotNetRef?.invokeMethodAsync("OnShortcut", "save");
          return;
        }
        if (e.ctrlKey || e.metaKey || e.altKey) return;

        const map = {
          "1": "mode-paddock",
          "2": "mode-design",
          "3": "mode-hotlap",
          "4": "mode-race",
          "f": "fit",
          "v": "tool-select",
          "d": "tool-draw",
          "b": "tool-tangent",
          "k": "tool-kerb",
          "p": "tool-pit",
          "m": "tool-markers",
          "t": "tool-scenery",
          "c": "toggle-comb",
          "g": "toggle-grid",
          "r": "toggle-racing-line",
          "delete": "delete-node",
          "backspace": "delete-node",
          "escape": "deselect"
        };

        const action = map[key];
        if (action) {
          e.preventDefault();
          dotNetRef?.invokeMethodAsync("OnShortcut", action);
        }
      };
      window.addEventListener("keydown", handler);
    },
    detach() {
      if (handler) {
        window.removeEventListener("keydown", handler);
        handler = null;
      }
      dotNetRef = null;
    }
  };
})();
