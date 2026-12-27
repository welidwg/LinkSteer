(() => {
  "use strict";

  const CAP_STEPS = [0, 5, 10, 25, 50];
  const LANES = ["Default", "Combine", "Ethernet", "Wi-Fi", "Mobile USB"];
  const ADAPTER_NAMES = ["Ethernet", "Wi-Fi", "Mobile USB"];

  const PRESETS = {
    combine: {
      outage: false,
      lanes: { steam: "Combine", brave: "Combine", valorant: "Mobile USB", discord: "Ethernet" }
    },
    gamer: {
      outage: false,
      lanes: { steam: "Ethernet", brave: "Wi-Fi", valorant: "Mobile USB", discord: "Ethernet" }
    },
    outage: {
      outage: true,
      lanes: { steam: "Combine", brave: "Ethernet", valorant: "Mobile USB", discord: "Ethernet" }
    }
  };

  const SUN_SVG = `<circle cx="12" cy="12" r="4"/><path d="M12 2v2m0 16v2M4.93 4.93l1.41 1.41m11.32 11.32 1.41 1.41M2 12h2m16 0h2M4.93 19.07l1.41-1.41m11.32-11.32 1.41-1.41"/>`;
  const MOON_SVG = `<path d="M21 12.79A9 9 0 1 1 11.21 3 7 7 0 0 0 21 12.79Z"/>`;
  const CLOSE_SVG = `<svg viewBox="0 0 16 16" fill="none" stroke="currentColor" stroke-width="1.5" stroke-linecap="round" aria-hidden="true"><path d="M4 4l8 8M12 4l-8 8"/></svg>`;

  const reducedMotion = window.matchMedia && window.matchMedia("(prefers-reduced-motion: reduce)").matches;

  const state = {
    theme: localStorage.getItem("ls-theme") === "light" ? "light" : "dark",
    routingEnabled: true,
    ethernetOutage: false,
    activePreset: "combine",
    dnsSteered: 128,
    adapters: [
      {
        name: "Ethernet",
        color: "#3b82f6",
        latencyMs: 14,
        baseLat: 14,
        ip: "192.168.1.42",
        speed: "1000 Mbps",
        publicIp: "197.7.42.18",
        checkedIp: null,
        capGb: 0,
        usedGb: 0
      },
      {
        name: "Wi-Fi",
        color: "#8b5cf6",
        latencyMs: 26,
        baseLat: 26,
        ip: "192.168.1.108",
        speed: "866 Mbps",
        publicIp: "105.159.14.92",
        checkedIp: null,
        capGb: 0,
        usedGb: 0
      },
      {
        name: "Mobile USB",
        color: "#f59e0b",
        latencyMs: 38,
        baseLat: 38,
        ip: "172.20.10.2",
        speed: "425 Mbps",
        publicIp: "41.226.88.204",
        checkedIp: null,
        capGb: 10,
        usedGb: 3.4
      }
    ],
    apps: [
      { id: "steam", name: "steam", glyph: "S", color: "#1d4ed8", rateKbps: 18420, lane: "Combine", prevLane: "Ethernet", child: true, block: false },
      { id: "valorant", name: "VALORANT", glyph: "V", color: "#dc2626", rateKbps: 420, lane: "Mobile USB", prevLane: "Mobile USB", child: true, block: false },
      { id: "brave", name: "brave", glyph: "B", color: "#ea580c", rateKbps: 2860, lane: "Combine", prevLane: "Wi-Fi", child: true, block: false },
      { id: "discord", name: "Discord", glyph: "D", color: "#4f46e5", rateKbps: 96, lane: "Ethernet", prevLane: "Ethernet", child: false, block: false }
    ],
    activeNow: [
      { id: "spotify", name: "Spotify", glyph: "S", color: "#15803d", rateKbps: 48 },
      { id: "obs64", name: "obs64", glyph: "O", color: "#334155", rateKbps: 4198 }
    ]
  };

  const els = {
    html: document.documentElement,
    navLogo: document.getElementById("nav-logo"),
    winLogo: document.getElementById("win-logo"),
    themeToggle: document.getElementById("theme-toggle"),
    themeIcon: document.getElementById("theme-icon"),
    repoStars: document.getElementById("repo-stars"),
    releaseKicker: document.getElementById("release-kicker"),
    presetTabs: Array.from(document.querySelectorAll("[data-preset]")),
    outageToggle: document.getElementById("outage-toggle"),
    outageLabel: document.getElementById("outage-label"),
    panicBtn: document.getElementById("panic-btn"),
    routingSwitch: document.getElementById("routing-switch"),
    combineAllSwitch: document.getElementById("combine-all-switch"),
    svcDot: document.getElementById("svc-dot"),
    svcText: document.getElementById("svc-text"),
    rescueNote: document.getElementById("rescue-note"),
    adaptersGrid: document.getElementById("adapters-grid"),
    appsList: document.getElementById("apps-list"),
    activeNowWrap: document.getElementById("active-now-wrap"),
    activeNowChips: document.getElementById("active-now-chips"),
    footerStats: document.getElementById("win-footer-stats"),
    footerVersion: document.getElementById("win-footer-version"),
    downloadBtn: document.getElementById("download-btn"),
    downloadBtnText: document.getElementById("download-btn-text"),
    ctaDownloadBtn: document.getElementById("cta-download-btn"),
    navDownload: document.getElementById("nav-download"),
    releaseMeta: document.getElementById("release-meta"),
    shaLink: document.getElementById("sha-link"),
    copyHashBtn: document.getElementById("copy-hash-btn"),
    hashCmd: document.getElementById("hash-cmd")
  };

  function formatRate(kbps) {
    return kbps >= 1024 ? `${(kbps / 1024).toFixed(1)} MB/s` : `${Math.round(kbps)} KB/s`;
  }

  function applyTheme(theme) {
    state.theme = theme;
    els.html.setAttribute("data-theme", theme);
    localStorage.setItem("ls-theme", theme);
    const logo = theme === "dark" ? "assets/logo-dark.png" : "assets/logo-light.png";
    els.navLogo.src = logo;
    els.winLogo.src = logo;
    els.themeIcon.innerHTML = theme === "dark" ? SUN_SVG : MOON_SVG;
  }

  function isAdapterDown(name) {
    return name === "Ethernet" && state.ethernetOutage;
  }

  function getActiveAdapterNames() {
    return ADAPTER_NAMES.filter((name) => !isAdapterDown(name));
  }

  function computeAdapterRates() {
    const totals = { Ethernet: 0, "Wi-Fi": 0, "Mobile USB": 0 };
    const upAdapters = getActiveAdapterNames();

    for (const app of state.apps) {
      if (!state.routingEnabled || app.lane === "Default") {
        continue;
      }
      if (app.lane === "Combine") {
        if (upAdapters.length === 0) {
          continue;
        }
        const share = app.rateKbps / upAdapters.length;
        for (const name of upAdapters) {
          totals[name] += share;
        }
        continue;
      }
      if (isAdapterDown(app.lane)) {
        if (!app.block) {
          totals["Wi-Fi"] += app.rateKbps * 0.25;
        }
        continue;
      }
      totals[app.lane] += app.rateKbps;
    }

    return totals;
  }

  function render() {
    const rates = computeAdapterRates();
    const upCount = getActiveAdapterNames().length;

    els.routingSwitch.setAttribute("aria-checked", String(state.routingEnabled));
    els.svcDot.classList.toggle("paused", !state.routingEnabled);
    els.svcText.textContent = state.routingEnabled ? "Service connected" : "Routing paused";
    els.outageToggle.setAttribute("aria-pressed", String(state.ethernetOutage));
    els.outageLabel.textContent = state.ethernetOutage ? "Restore Ethernet" : "Simulate Ethernet outage";
    els.rescueNote.hidden = !(state.routingEnabled && state.ethernetOutage);

    const allCombined = state.apps.length > 0 && state.apps.every((a) => a.lane === "Combine");
    els.combineAllSwitch.setAttribute("aria-checked", String(allCombined && state.routingEnabled));

    els.presetTabs.forEach((tab) => {
      tab.setAttribute("aria-pressed", String(tab.dataset.preset === state.activePreset));
    });

    // Adapter cards
    els.adaptersGrid.innerHTML = "";
    for (const a of state.adapters) {
      const down = isAdapterDown(a.name);
      const card = document.createElement("div");
      card.className = "adapter-card";

      const capPct = a.capGb > 0 ? Math.min(100, Math.round((a.usedGb / a.capGb) * 100)) : 0;
      const capHtml = a.capGb > 0
        ? `<div class="cap-wrap">
             <div class="cap-meta mono">
               <span>${a.usedGb.toFixed(1)} / ${a.capGb} GB</span>
               <span>${capPct}%</span>
             </div>
             <div class="cap-track"><div class="cap-fill" style="width:${capPct}%"></div></div>
           </div>`
        : "";

      const statusText = down ? "No internet" : "Up";
      const rateText = down ? "0 B/s" : formatRate(rates[a.name] || 0);
      const latText = down ? "Timeout" : `${a.latencyMs} ms`;

      card.innerHTML = `
        <div class="adapter-top">
          <div class="adapter-name">
            <span class="kind-dot" style="background:${a.color}"></span>
            <span>${a.name}</span>
          </div>
          <span class="adapter-status ${down ? "warn" : ""}">${statusText}</span>
        </div>
        <div class="adapter-mid">
          <span class="adapter-rate mono" data-rate-val="${a.name}">${rateText}</span>
          <span class="adapter-lat mono ${down ? "warn" : ""}" data-lat-val="${a.name}">${latText}</span>
        </div>
        <div class="adapter-meta mono">
          <span>${a.ip}</span>
          <span>${a.speed}</span>
        </div>
        ${capHtml}
        <div class="adapter-actions">
          <button class="btn" type="button" data-check-ip="${a.name}" ${down ? "disabled" : ""}>${a.checkedIp || "Check IP"}</button>
          <button class="btn" type="button" data-cycle-cap="${a.name}">${a.capGb > 0 ? `Cap: ${a.capGb} GB` : "Cap: Off"}</button>
        </div>
      `;
      els.adaptersGrid.appendChild(card);
    }

    // App rows
    els.appsList.innerHTML = "";
    for (const app of state.apps) {
      const isCombine = state.routingEnabled && app.lane === "Combine";
      const down = state.routingEnabled && app.lane !== "Combine" && isAdapterDown(app.lane);
      let subHtml = "";

      if (isCombine) {
        if (upCount >= 2) {
          subHtml = `<div class="app-sub combine">Combining ${upCount} lines</div>`;
        } else if (upCount === 1) {
          subHtml = `<div class="app-sub">1 line active</div>`;
        } else {
          subHtml = `<div class="app-sub ${app.block ? "blocked" : ""}">${app.block ? "Down · Blocked" : "Down · Using default"}</div>`;
        }
      } else if (down) {
        subHtml = `<div class="app-sub ${app.block ? "blocked" : ""}">${app.block ? "Down · Blocked" : "Down · Using default"}</div>`;
      }

      const pillsHtml = LANES.map((lane) => {
        const isActive = state.routingEnabled && app.lane === lane;
        const isComb = lane === "Combine";
        const dots = isComb
          ? `<span class="dual-dots" aria-hidden="true"><span class="dot-cyan"></span><span class="dot-amber"></span></span>`
          : "";
        return `<button class="lane-pill ${isComb ? "combine-pill" : ""} ${isActive ? "active" : ""}" type="button" data-app="${app.id}" data-lane="${lane}">${dots}${lane}</button>`;
      }).join("");

      const row = document.createElement("div");
      row.className = "app-row";
      row.innerHTML = `
        <div class="app-info">
          <span class="app-badge" style="background:${app.color}">${app.glyph}</span>
          <div style="min-width:0">
            <div class="app-name">${app.name}</div>
            ${subHtml}
          </div>
        </div>
        <div class="app-speed mono">${formatRate(app.rateKbps)}</div>
        <div class="lane-track" role="group" aria-label="${app.name} adapter">${pillsHtml}</div>
        <div class="row-actions">
          <button class="chip-toggle child" type="button" data-toggle-child="${app.id}" aria-pressed="${app.child}">Child</button>
          <button class="chip-toggle block" type="button" data-toggle-block="${app.id}" aria-pressed="${app.block}">Block</button>
          <button class="btn btn-remove" type="button" data-remove-app="${app.id}" aria-label="Remove ${app.name}">${CLOSE_SVG}</button>
        </div>
      `;
      els.appsList.appendChild(row);
    }

    // Active now
    els.activeNowWrap.hidden = state.activeNow.length === 0;
    els.activeNowChips.innerHTML = "";
    for (const item of state.activeNow) {
      const chip = document.createElement("div");
      chip.className = "active-chip";
      chip.innerHTML = `
        <span class="app-badge app-badge-sm" style="background:${item.color}">${item.glyph}</span>
        <span>${item.name}</span>
        <span class="mono" style="color:var(--text-3)">${formatRate(item.rateKbps)}</span>
        <button class="btn btn-add" type="button" data-add-active="${item.id}" aria-label="Add ${item.name}">+</button>
      `;
      els.activeNowChips.appendChild(chip);
    }

    const activeCount = state.routingEnabled ? state.apps.filter((a) => a.lane !== "Default").length : 0;
    els.footerStats.textContent = state.routingEnabled
      ? `${activeCount} active rules · DNS steered: ${state.dnsSteered}`
      : "Paused";
  }

  function tickTelemetry() {
    if (document.hidden || reducedMotion || !state.routingEnabled) {
      return;
    }
    const rates = computeAdapterRates();
    for (const a of state.adapters) {
      const down = isAdapterDown(a.name);
      const baseMbps = (rates[a.name] || 0) / 1024;
      const jitter = down ? 0 : (Math.random() - 0.5) * 0.06 * Math.max(baseMbps, 0.2);
      const nextMbps = down ? 0 : Math.max(0, baseMbps + jitter);
      a.latencyMs = down ? -1 : Math.max(6, a.baseLat + Math.round((Math.random() - 0.5) * 2));

      const rateEl = els.adaptersGrid.querySelector(`[data-rate-val="${a.name}"]`);
      const latEl = els.adaptersGrid.querySelector(`[data-lat-val="${a.name}"]`);
      if (rateEl) {
        rateEl.textContent = down ? "0 B/s" : formatRate(nextMbps * 1024);
      }
      if (latEl && !down) {
        latEl.textContent = `${a.latencyMs} ms`;
      }
    }
  }

  // Events
  els.presetTabs.forEach((tab) => {
    tab.addEventListener("click", () => {
      const key = tab.dataset.preset;
      const preset = PRESETS[key];
      if (!preset) {
        return;
      }
      state.activePreset = key;
      state.routingEnabled = true;
      state.ethernetOutage = preset.outage;
      for (const app of state.apps) {
        if (preset.lanes[app.id]) {
          app.lane = preset.lanes[app.id];
        }
      }
      state.dnsSteered += 4;
      render();
    });
  });

  els.adaptersGrid.addEventListener("click", (e) => {
    const ipBtn = e.target.closest("[data-check-ip]");
    if (ipBtn) {
      const a = state.adapters.find((x) => x.name === ipBtn.dataset.checkIp);
      if (a) {
        a.checkedIp = a.publicIp;
        render();
      }
      return;
    }
    const capBtn = e.target.closest("[data-cycle-cap]");
    if (capBtn) {
      const a = state.adapters.find((x) => x.name === capBtn.dataset.cycleCap);
      if (a) {
        const idx = CAP_STEPS.findIndex((s) => s > a.capGb);
        a.capGb = idx >= 0 ? CAP_STEPS[idx] : 0;
        a.usedGb = a.capGb > 0 ? Math.max(a.usedGb, 0.7) : 0;
        render();
      }
    }
  });

  els.appsList.addEventListener("click", (e) => {
    const pill = e.target.closest("[data-lane]");
    if (pill) {
      const app = state.apps.find((x) => x.id === pill.dataset.app);
      if (app) {
        state.routingEnabled = true;
        if (app.lane !== "Combine" && pill.dataset.lane === "Combine") {
          app.prevLane = app.lane;
        }
        app.lane = pill.dataset.lane;
        if (pill.dataset.lane !== "Default") {
          state.dnsSteered += 2;
        }
        render();
      }
      return;
    }
    const childBtn = e.target.closest("[data-toggle-child]");
    if (childBtn) {
      const app = state.apps.find((x) => x.id === childBtn.dataset.toggleChild);
      if (app) {
        app.child = !app.child;
        render();
      }
      return;
    }
    const blockBtn = e.target.closest("[data-toggle-block]");
    if (blockBtn) {
      const app = state.apps.find((x) => x.id === blockBtn.dataset.toggleBlock);
      if (app) {
        app.block = !app.block;
        render();
      }
      return;
    }
    const remBtn = e.target.closest("[data-remove-app]");
    if (remBtn) {
      const idx = state.apps.findIndex((x) => x.id === remBtn.dataset.removeApp);
      if (idx >= 0) {
        const [removed] = state.apps.splice(idx, 1);
        state.activeNow.push({ id: removed.id, name: removed.name, glyph: removed.glyph, color: removed.color, rateKbps: removed.rateKbps });
        render();
      }
    }
  });

  els.activeNowChips.addEventListener("click", (e) => {
    const addBtn = e.target.closest("[data-add-active]");
    if (!addBtn) {
      return;
    }
    const idx = state.activeNow.findIndex((x) => x.id === addBtn.dataset.addActive);
    if (idx >= 0) {
      const [item] = state.activeNow.splice(idx, 1);
      state.apps.push({ ...item, lane: "Combine", prevLane: "Wi-Fi", child: true, block: false });
      state.dnsSteered += 2;
      render();
    }
  });

  els.combineAllSwitch.addEventListener("click", () => {
    if (state.apps.length === 0) {
      return;
    }
    const allCombined = state.apps.every((a) => a.lane === "Combine");
    state.routingEnabled = true;
    for (const app of state.apps) {
      if (allCombined) {
        app.lane = app.prevLane && app.prevLane !== "Combine" ? app.prevLane : "Ethernet";
      } else {
        if (app.lane !== "Combine") {
          app.prevLane = app.lane;
        }
        app.lane = "Combine";
      }
    }
    render();
  });

  els.routingSwitch.addEventListener("click", () => {
    state.routingEnabled = !state.routingEnabled;
    render();
  });

  els.panicBtn.addEventListener("click", () => {
    state.routingEnabled = false;
    render();
  });

  els.outageToggle.addEventListener("click", () => {
    state.ethernetOutage = !state.ethernetOutage;
    if (state.ethernetOutage) {
      state.routingEnabled = true;
      state.dnsSteered += 4;
    }
    render();
  });

  els.themeToggle.addEventListener("click", () => {
    applyTheme(state.theme === "dark" ? "light" : "dark");
  });

  els.copyHashBtn.addEventListener("click", async () => {
    try {
      await navigator.clipboard.writeText(els.hashCmd.textContent.trim());
      els.copyHashBtn.textContent = "Copied";
      setTimeout(() => {
        els.copyHashBtn.textContent = "Copy";
      }, 1600);
    } catch {
      els.copyHashBtn.textContent = "Select & copy";
    }
  });

  // Single subtle entrance reveal
  if ("IntersectionObserver" in window && !reducedMotion) {
    const io = new IntersectionObserver(
      (entries) => {
        for (const entry of entries) {
          if (entry.isIntersecting) {
            entry.target.classList.add("is-visible");
            io.unobserve(entry.target);
          }
        }
      },
      { threshold: 0.1 }
    );
    document.querySelectorAll(".reveal").forEach((el) => io.observe(el));
  } else {
    document.querySelectorAll(".reveal").forEach((el) => el.classList.add("is-visible"));
  }

  // Live GitHub release & star count
  async function loadGitHubData() {
    try {
      const [relRes, repoRes] = await Promise.all([
        fetch("https://api.github.com/repos/welidwg/LinkSteer/releases/latest", { headers: { Accept: "application/vnd.github+json" } }),
        fetch("https://api.github.com/repos/welidwg/LinkSteer", { headers: { Accept: "application/vnd.github+json" } })
      ]);

      if (relRes.ok) {
        const data = await relRes.json();
        const tag = data.tag_name;
        const assets = Array.isArray(data.assets) ? data.assets : [];
        const exe = assets.find((a) => typeof a.name === "string" && a.name.toLowerCase().endsWith(".exe"));
        const sha = assets.find((a) => typeof a.name === "string" && a.name.toLowerCase().endsWith(".exe.sha256"));

        if (tag) {
          els.releaseKicker.textContent = `Windows 10 & 11 (x64) · GPL-3.0 · ${tag}`;
          els.footerVersion.textContent = tag;
        }
        if (exe && exe.browser_download_url) {
          const sizeMb = exe.size ? ` (${(exe.size / (1024 * 1024)).toFixed(1)} MB)` : "";
          els.downloadBtn.href = exe.browser_download_url;
          els.downloadBtnText.textContent = `Download for Windows${sizeMb}`;
          els.ctaDownloadBtn.href = exe.browser_download_url;
          els.ctaDownloadBtn.textContent = `Download ${tag}`;
          els.navDownload.href = exe.browser_download_url;
          els.releaseMeta.textContent = `${tag} · Auto-installs .NET 10 Runtime if missing · SHA-256 verified`;
          els.hashCmd.textContent = `Get-FileHash .\\${exe.name} -Algorithm SHA256`;
        }
        if (sha && sha.browser_download_url) {
          els.shaLink.href = sha.browser_download_url;
          els.shaLink.textContent = "Verify .sha256";
        }
      }

      if (repoRes.ok) {
        const repo = await repoRes.json();
        if (typeof repo.stargazers_count === "number" && repo.stargazers_count > 0) {
          els.repoStars.textContent = `${repo.stargazers_count}`;
          els.repoStars.hidden = false;
        }
      }
    } catch {
      // Keep static fallback links when offline or rate-limited.
    }
  }

  applyTheme(state.theme);
  render();
  loadGitHubData();
  if (!reducedMotion) {
    setInterval(tickTelemetry, 1600);
  }
})();
