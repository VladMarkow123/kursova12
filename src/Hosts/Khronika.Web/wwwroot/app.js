// Хроніка 2.0 — мінімум JS: тема, мобільне меню, гарячі клавіші.
(function () {
  const root = document.documentElement;
  const modes = ["system", "light", "dark"];
  const labels = { system: "Тема: системна", light: "Тема: світла", dark: "Тема: темна" };

  function current() {
    try { return localStorage.getItem("theme") || "system"; } catch { return "system"; }
  }
  function apply(mode) {
    if (mode === "light" || mode === "dark") root.setAttribute("data-theme", mode);
    else root.removeAttribute("data-theme");
    document.querySelectorAll("[data-theme-toggle]").forEach(b => {
      b.setAttribute("aria-label", labels[mode]);
      b.setAttribute("title", labels[mode]);
      b.querySelectorAll("[data-theme-icon]").forEach(i => i.hidden = i.getAttribute("data-theme-icon") !== mode);
    });
    document.querySelectorAll("input[name=theme]").forEach(r => r.checked = r.value === mode);
  }
  function set(mode) {
    try { localStorage.setItem("theme", mode); } catch { }
    apply(mode);
  }

  document.addEventListener("click", e => {
    const toggle = e.target.closest("[data-theme-toggle]");
    if (toggle) { set(modes[(modes.indexOf(current()) + 1) % modes.length]); return; }
    const menu = e.target.closest("[data-menu-toggle]");
    if (menu) {
      const header = menu.closest(".header");
      const open = header.classList.toggle("is-open");
      menu.setAttribute("aria-expanded", open ? "true" : "false");
    }
  });
  document.addEventListener("change", e => {
    if (e.target.matches("input[name=theme]")) set(e.target.value);
  });

  // Гарячі клавіші: "/" — пошук; кнопки з data-hotkey (розмітка).
  document.addEventListener("keydown", e => {
    if (e.ctrlKey || e.metaKey || e.altKey) return;
    const tag = (e.target.tagName || "").toLowerCase();
    const typing = tag === "input" || tag === "textarea" || e.target.isContentEditable;
    if (!typing && e.key === "/") {
      const s = document.querySelector("input[type=search]");
      if (s) { e.preventDefault(); s.focus(); }
      return;
    }
    if (typing) return;
    const key = e.key.toLowerCase();
    const btn = document.querySelector(`[data-hotkey="${key === "backspace" ? "backspace" : key}"]`);
    if (btn && !btn.disabled) { e.preventDefault(); btn.click(); }
  });

  apply(current());
  if (window.Blazor && Blazor.addEventListener) Blazor.addEventListener("enhancedload", () => apply(current()));
})();
