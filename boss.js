// The owner's ban menu (Ctrl+F1, or #admin on a phone). This is only the form: the password is checked on the server and every action there needs
// the sign-in it hands out, so there is nothing in here to get around. The sign-in lives in this page's memory only, never saved.
(() => {
  if (window.top !== window.self) return;   // never inside somebody else's page
  const API = location.hostname === "127.0.0.1" ? "http://127.0.0.1:8832/api/boss/" : "https://questshade-presets.questshade.workers.dev/api/boss/";
  let token = null, data = null, code = null, idle = 0, box = null;
  const el = (tag, o = {}, ...kids) => {
    const e = document.createElement(tag);
    for (const [k, v] of Object.entries(o)) if (k.startsWith("on")) e.addEventListener(k.slice(2), v); else if (k in e && k !== "list") e[k] = v; else e.setAttribute(k, v);
    e.append(...kids.filter(x => x != null)); return e;   // names only ever go in as text
  };
  const css = `
  #boss { width: min(680px, calc(100vw - 20px)); max-height: calc(100dvh - 20px); padding: 0; border: 1px solid rgba(255,255,255,.14); border-radius: 20px; background: #131317; color: var(--text); font: 15px/1.5 Inter, system-ui, sans-serif; box-shadow: 0 30px 120px rgba(0,0,0,.7); overflow: auto; overscroll-behavior: contain; }
  #boss::backdrop { background: rgba(5,5,8,.72); backdrop-filter: blur(6px); }
  #boss * { box-sizing: border-box; }
  #boss [hidden] { display: none !important; }
  #boss .in { padding: 24px; display: grid; gap: 18px; }
  #boss header { display: flex; align-items: center; gap: 12px; }
  #boss h2 { margin: 0; flex: 1; font: 700 22px/1.2 var(--display); }
  #boss h3 { margin: 6px 0 0; font: 700 16px/1.3 var(--display); }
  #boss p { margin: 0; color: var(--dim); }
  #boss form, #boss .f { display: grid; gap: 14px; }
  #boss label.t { display: grid; gap: 6px; font-weight: 600; font-size: 14px; }
  #boss label.t small, #boss .t small { font-weight: 400; color: var(--dim); font-size: 13px; }
  #boss input[type=text], #boss input[type=password], #boss input[type=number], #boss select { width: 100%; min-width: 0; height: 46px; padding: 0 14px; border-radius: 12px; border: 1px solid rgba(255,255,255,.16); background: #0c0c0f; color: var(--text); font: 16px Inter, system-ui, sans-serif; }
  #boss :is(input, select, button):focus-visible { outline: 2px solid var(--amber); outline-offset: 2px; }
  #boss button { height: 44px; padding: 0 18px; border-radius: 12px; border: 1px solid rgba(255,255,255,.16); background: rgba(255,255,255,.06); color: var(--text); font: 600 15px Inter, system-ui, sans-serif; cursor: pointer; }
  #boss button:hover { background: rgba(255,255,255,.12); }
  #boss button:disabled { opacity: .5; cursor: default; }
  #boss button.go { background: linear-gradient(135deg, var(--amber), var(--orange) 60%); border: 0; color: #1a0c00; }
  #boss button.ban { background: #e5322b; border: 0; color: #fff; }
  #boss button.x { width: 40px; height: 40px; padding: 0; border-radius: 50%; font-size: 20px; line-height: 1; }
  #boss .picks { display: flex; flex-wrap: wrap; gap: 8px; }
  #boss .picks button { height: 40px; padding: 0 14px; font-weight: 500; }
  #boss .picks button[aria-pressed=true] { background: rgba(255,138,30,.18); border-color: var(--orange); color: var(--amber); font-weight: 600; }
  #boss .own { display: grid; grid-template-columns: 1fr 1fr; gap: 8px; }
  #boss .who { display: grid; border: 1px solid var(--line); border-radius: 12px; overflow: hidden; }
  #boss .who button { display: flex; justify-content: space-between; gap: 12px; height: auto; min-height: 42px; padding: 8px 14px; border: 0; border-radius: 0; background: none; font-weight: 500; text-align: left; }
  #boss .who button:hover { background: rgba(255,255,255,.07); }
  #boss .who span:last-child { color: var(--dim); font-weight: 400; white-space: nowrap; }
  #boss .check { display: flex; align-items: center; gap: 10px; } #boss .check input { width: 20px; height: 20px; accent-color: var(--orange); }
  #boss .err { color: #ff8a80; min-height: 0; } #boss .err:empty { display: none; }
  #boss .sure { display: grid; gap: 12px; padding: 16px; border-radius: 14px; background: rgba(229,50,43,.12); border: 1px solid rgba(229,50,43,.5); } #boss .sure p { color: var(--text); }
  #boss .row { display: flex; flex-wrap: wrap; gap: 10px; }
  #boss .one { display: flex; align-items: center; gap: 14px; padding: 12px 14px; border: 1px solid var(--line); border-radius: 14px; background: var(--panel); }
  #boss .one > div { flex: 1; min-width: 0; } #boss .one b { overflow-wrap: anywhere; } #boss .one small { display: block; color: var(--dim); font-size: 13px; overflow-wrap: anywhere; }
  #boss .list { display: grid; gap: 8px; }
  #boss hr { width: 100%; margin: 0; border: 0; border-top: 1px solid var(--line); }
  @media (max-width: 520px) { #boss .in { padding: 18px 16px; } #boss .own { grid-template-columns: 1fr 1fr; } }`;

  const ask = async (what, body) => {
    let r, j = null;
    try { r = await fetch(API + what, { method: "POST", credentials: "omit", referrerPolicy: "no-referrer", headers: { "Content-Type": "application/json", ...(token ? { Authorization: "Bearer " + token } : {}) }, body: JSON.stringify(body || {}) }); j = await r.json(); }
    catch { throw new Error("Can't reach the server. Try again"); }
    if (r.status === 401 && token) { token = data = null; signIn("You were signed out. Sign in again"); throw null; }
    if (!r.ok) throw new Error(j?.error || "That didn't work. Try again");
    return j;
  };
  const awake = () => { clearTimeout(idle); if (token) idle = setTimeout(() => out("Signed out, because nothing happened for 15 minutes"), 15 * 60000); };
  const out = why => { if (token) ask("out").catch(() => { }); token = data = null; clearTimeout(idle); signIn(why); };

  const show = (title, ...kids) => {
    const top = el("header", {}, el("h2", { textContent: title }), token ? el("button", { type: "button", textContent: "Sign out", onclick: () => out() }) : null, el("button", { type: "button", className: "x", textContent: "×", ariaLabel: "Close", onclick: () => box.close() }));
    box.replaceChildren(el("div", { className: "in" }, top, ...kids));
  };
  // Runs a button's work once, says what went wrong under it.
  const work = async (btn, err, f) => { if (btn.disabled) return; btn.disabled = true; err.textContent = ""; try { await f(); awake(); } catch (e) { if (e) err.textContent = e.message; } btn.disabled = false; };

  function signIn(note) {
    const p = el("input", { type: "password", name: "password", autocomplete: "current-password", required: true, maxLength: 200 }), err = el("p", { className: "err", role: "alert" }), go = el("button", { className: "go", textContent: "Sign in" });
    show("Ban menu", note ? el("p", { textContent: note }) : null, el("form", { onsubmit: e => { e.preventDefault(); work(go, err, async () => { const r = await ask("in", { password: p.value }); p.value = ""; token = r.token; data = await ask("list"); main(); }); } },
      el("input", { type: "text", name: "username", autocomplete: "username", value: "QuestShade", hidden: true }), el("label", { className: "t" }, "Password", p), err, go));
    p.focus();
  }

  function choose() {
    const a = el("input", { type: "password", autocomplete: "new-password", required: true, minLength: 12, maxLength: 200 }), b = el("input", { type: "password", autocomplete: "new-password", required: true, maxLength: 200 }), err = el("p", { className: "err", role: "alert" }), go = el("button", { className: "go", textContent: "Save password" });
    show("Choose your password", el("p", { textContent: "Only you will know it: the server keeps a scrambled version that can't be turned back. Four random words are strong and easy to remember." }),
      el("form", { onsubmit: e => { e.preventDefault(); work(go, err, async () => {
        if (a.value !== b.value) throw new Error("The two passwords aren't the same");
        const r = await ask("new", { code, password: a.value }); code = null; a.value = b.value = ""; token = r.token; data = await ask("list"); main("Password saved. You're signed in.");
      }); } }, el("input", { type: "text", name: "username", autocomplete: "username", value: "QuestShade", hidden: true }), el("label", { className: "t" }, el("span", {}, "New password ", el("small", { textContent: "at least 12 characters" })), a), el("label", { className: "t" }, "Same password again", b), err, go));
    a.focus();
  }

  const plain = s => s.toLowerCase().replace(/[^a-z0-9\u0080-\uffff]/g, "");
  const left = u => { if (!u) return "forever"; const m = Math.max(1, Math.round((u - Date.now()) / 60000)); const t = m < 90 ? [m, "minute"] : m < 2880 ? [Math.round(m / 60), "hour"] : [Math.round(m / 1440), "day"]; return t[0] + " " + t[1] + (t[0] === 1 ? "" : "s") + " left"; };
  const LONG = [["1 hour", 1], ["1 day", 24], ["3 days", 72], ["1 week", 168], ["1 month", 720], ["Forever", 0], ["Other", -1]];
  const WHAT = [["All of QuestShade", 2, "The whole mod turns off for them."], ["Only the online stuff", 1, "No DLSS 5 and no preset browser or sharing. The rest still works."]];

  function main(note) {
    let hours = 168, what = 2;
    const name = el("input", { type: "text", maxLength: 40, autocomplete: "off", spellcheck: false, placeholder: "Overlay name or preset maker", oninput: () => { sug(); sure.replaceChildren(); go.hidden = false; } }), who = el("div", { className: "who", hidden: true });
    const why = el("input", { type: "text", maxLength: 80, autocomplete: "off", placeholder: "Optional. They will see this" }), err = el("p", { className: "err", role: "alert" }), sure = el("div"), info = el("p");
    const num = el("input", { type: "number", min: 1, max: 9999, value: 2, ariaLabel: "How many" }), unit = el("select", { ariaLabel: "Hours, days or weeks" }, ...[["hours", 1], ["days", 24], ["weeks", 168]].map(([t, v]) => el("option", { value: v, textContent: t }))), own = el("div", { className: "own", hidden: true }, num, unit); unit.value = "24";
    const hide = el("input", { type: "checkbox", checked: true }), hideRow = el("label", { className: "check", hidden: true }, hide, el("span"));
    const picks = (list, get, set) => { const d = el("div", { className: "picks" }); const draw = () => [...d.children].forEach((b, i) => b.setAttribute("aria-pressed", list[i][1] === get())); d.append(...list.map(([t, v]) => el("button", { type: "button", textContent: t, onclick: () => { set(v); draw(); sure.replaceChildren(); go.hidden = false; } }))); draw(); return d; };
    const long = picks(LONG, () => hours, v => { hours = v; own.hidden = v !== -1; }), kinds = picks(WHAT, () => what, v => { what = v; info.textContent = WHAT.find(w => w[1] === v)[2]; }); info.textContent = WHAT[0][2];
    const maker = () => data.makers.find(m => plain(m.name) === plain(name.value));
    const sug = () => {
      const q = plain(name.value), hit = q ? data.makers.filter(m => plain(m.name).includes(q) && plain(m.name) !== q).slice(0, 5) : [], m = q && maker();
      who.replaceChildren(...hit.map(m => el("button", { type: "button", onclick: () => { name.value = m.name; sug(); } }, el("span", { textContent: m.name }), el("span", { textContent: m.presets + (m.presets === 1 ? " preset" : " presets") })))); who.hidden = !hit.length;
      hideRow.hidden = !m; if (m) hideRow.lastChild.textContent = m.presets === 1 ? "Also hide their preset" : `Also hide their ${m.presets} presets`;
    };
    const go = el("button", { type: "submit", className: "ban", textContent: "Ban" });
    const form = el("form", { onsubmit: e => {
      e.preventDefault(); err.textContent = ""; const n = name.value.trim(), h = hours === -1 ? num.value * unit.value : hours, m = maker();
      if (!n) { err.textContent = "Type a name first"; name.focus(); return; }
      if (hours === -1 && !(h > 0)) { err.textContent = "Type how long"; num.focus(); return; }
      const time = hours === -1 ? `for ${num.value} ${num.value === "1" ? unit.selectedOptions[0].text.slice(0, -1) : unit.selectedOptions[0].text}` : h ? "for " + LONG.find(l => l[1] === h)[0] : "forever";
      const yes = el("button", { type: "button", className: "ban", textContent: "Yes, ban", onclick: () => work(yes, err, async () => { data = await ask("ban", { name: n, hours: h, what, why: why.value, hide: !!m && hide.checked }); main(`Banned “${n}” ${time}.`); }) });
      go.hidden = true;
      sure.replaceChildren(el("div", { className: "sure" }, el("p", { textContent: `Ban “${n}” from ${what === 2 ? "all of QuestShade" : "DLSS 5 and shared presets"} ${time}?` }), el("p", { textContent: (m && m.people > 1 ? `Up to ${m.people} different people shared presets with this name. ` : "") + "Everybody who uses this name gets banned, so make sure it isn't a common one." }), el("div", { className: "row" }, yes, el("button", { type: "button", textContent: "Cancel", onclick: () => { sure.replaceChildren(); go.hidden = false; } }))));
      yes.focus();
    } }, el("label", { className: "t" }, el("span", {}, "Name ", el("small", { textContent: "capitals, spaces and symbols don't matter" })), name), who, el("div", { className: "t f" }, el("b", { textContent: "How long" }), long, own), el("div", { className: "t f" }, el("b", { textContent: "What to block" }), kinds, info), el("label", { className: "t" }, "Reason", why), hideRow, err, go, sure);
    const lerr = el("p", { className: "err", role: "alert" });
    const list = el("div", { className: "list" }, ...data.bans.map(b => {
      let armed = false; const un = el("button", { type: "button", textContent: "Unban", onclick: () => { if (!armed) { armed = true; un.textContent = "Sure?"; setTimeout(() => { armed = false; un.textContent = "Unban"; }, 4000); return; } work(un, lerr, async () => { data = await ask("unban", { id: b.id }); main(`“${b.name}” is unbanned.`); }); } });
      return el("div", { className: "one" }, el("div", {}, el("b", { textContent: b.name }), el("small", { textContent: [b.what === 2 ? "All of QuestShade" : "Online stuff", left(b.until), b.hidden ? b.hidden + (b.hidden === 1 ? " preset hidden" : " presets hidden") : ""].filter(Boolean).join(" · ") }), b.why ? el("small", { textContent: "Reason: " + b.why }) : null), un);
    }));
    show("Ban menu", note ? el("p", { role: "status", textContent: note }) : null, form, el("hr"), el("h3", { textContent: data.bans.length ? `Banned right now (${data.bans.length})` : "Nobody is banned right now" }), lerr, list);
    name.focus({ preventScroll: true }); box.scrollTop = 0;
  }

  window.openBoss = c => {
    if (!box) {
      document.head.append(el("style", { textContent: css })); box = el("dialog", { id: "boss", ariaLabel: "Ban menu" }); document.body.append(box);
      box.addEventListener("input", awake); box.addEventListener("click", awake); box.addEventListener("close", () => { document.documentElement.style.overflow = ""; });
    }
    if (c) code = c;
    if (code) choose(); else if (token) ask("list").then(d => { data = d; main(); }, () => { }); else signIn();
    if (!box.open) { box.showModal(); document.documentElement.style.overflow = "hidden"; box.querySelector("input[type=password], input[type=text]:not([hidden])")?.focus(); }
  };
})();
