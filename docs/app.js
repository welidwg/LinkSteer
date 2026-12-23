(() => {
  "use strict";

  const CAP_STEPS = [0, 5, 10, 25, 50];
  const LANES = ["Default", "Ethernet", "Wi-Fi", "Mobile USB"];

  const state = {
    theme: localStorage.getItem("ls-theme") === "light" ? "light" : "dark",
    routingEnabled: true,
    ethernetOutage: false,
    dnsSteered: 128,
    adapters: [
      {
        name: "Ethernet",
        color: "#3b82f6",
        latencyMs: 11,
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
        latencyMs: 23,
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
        latencyMs: 36,
        ip: "172.20.10.2",
        speed: "425 Mbps",
        publicIp: "41.226.88.204",
        checkedIp: null,
        capGb: 10,
        usedGb: 3.4
      }
    ],
    apps: [
      { id: "valorant", name: "VALORANT", glyph: "V", color: "#ef4444", rateKbps: 420, lane: "Mobile USB", child: true, block: false },
      { id: "steam", name: "steam", glyph: "S", color: "#1d4ed8", rateKbps: 14130, lane: "Ethernet", child: true, block: false },
      { id: "brave", name: "brave", glyph: "B", color: "#ea580c", rateKbps: 1640, lane: "Wi-Fi", child: true, block: false },
      { id: "discord", name: "Discord", glyph: "D", color: "#5865f2", rateKbps: 96, lane: "Ethernet", child: false, block: false }
    ],
    activeNow: [
      { id: "spotify", name: "Spotify", glyph: "S", color: "#16a34a", rateKbps: 48 },
      { id: "obs64", name: "obs64", glyph: "O", color: "#334155", rateKbps: 4198 }
    ]
  };

  const els = {
    html: document.documentElement,
    navLogo: document.getElementById("nav-logo"),
    winLogo: document.getElementById("win-logo"),
    themeToggle: document.getElementById("theme-toggle"),
    outageToggle: document.getElementById("outage-toggle"),
    outageLabel: document.getElementById("outage-label"),
    panicBtn: document.getElementById("panic-btn"),
    routingSwitch: document.getElementById("routing-switch"),
    svcDot: document.getElementById("svc-dot"),
    svcText: document.getElementById("svc-text"),
    rescueBadge: document.getElementById("rescue-badge"),
    adaptersGrid: document.getElementById("adapters-grid"),
    appsList: document.getElementById("apps-list"),
    activeNowWrap: document.getElementById("active-now-wrap"),
    activeNowChips: document.getElementById("active-now-chips"),
    footerStats: document.getElementById("win-footer-stats"),
    footerVersion: document.getElementById("win-footer-version"),
    downloadBtn: document.getElementById("download-btn"),
    navDownload: document.getElementById("nav-download"),
    releaseMeta: document.getElementById("release-meta"),
    shaLink: document.getElementById("sha-link"),
    copyHashBtn: document.getElementById("copy-hash-btn"),
    hashCmd: document.getElementById("hash-cmd")
  };

  function formatRate(kbps) {
    if (kbps >= 1024) {
      return `${(kbps / 1024).toFixed(1)} MB/s`;
    }
    return `${Math.round(kbps)} KB/s`;
  }

  function applyTheme(theme) {
    state.theme = theme;
    els.html.setAttribute("data-theme", theme);
    localStorage.setItem("ls-theme", theme);
    const logo = theme === "dark" ? "assets/logo-dark.png" : "assets/logo-light.png";
    els.navLogo.src = logo;
    els.winLogo.src = logo;
    els.themeToggle.textContent = theme === "dark" ? "☀" : "☾";
  }

  function isAdapterDown(name) {
    return name === "Ethernet" && state.ethernetOutage;
  }

  function computeAdapterRates() {
    const totals = { Ethernet: 0, "Wi-Fi": 0, "Mobile USB": 0 };
    for (const app of state.apps) {
      if (!state.routingEnabled || app.lane === "Default") {
        continue;
      }
      if (isAdapterDown(app.lane)) {
        if (!app.block) {
          totals["Wi-Fi"] += app.rateKbps * 0.2;
        }
        continue;
      }
      totals[app.lane] += app.rateKbps;
    }
    return totals;
  }

  function render() {
    const rates = computeAdapterRates();

    els.routingSwitch.setAttribute("aria-checked", String(state.routingEnabled));
    els.svcDot.classList.toggle("paused", !state.routingEnabled);
    els.svcText.textContent = state.routingEnabled ? "Service connected" : "Routing paused (Panic / Disabled)";
    els.outageToggle.setAttribute("aria-pressed", String(state.ethernetOutage));
    els.outageLabel.textContent = state.ethernetOutage
      ? "Ethernet Outage Active (Click to Restore)"
      : "Simulate Ethernet Outage";
    els.rescueBadge.hidden = !(state.routingEnabled && state.ethernetOutage);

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
               <span>${a.usedGb.toFixed(2)} / ${a.capGb} GB</span>
               <span style="color:var(--purple);font-weight:600">${capPct}%</span>
             </div>
             <div class="cap-track"><div class="cap-fill" style="width:${capPct}%"></div></div>
           </div>`
        : "";

      const statusText = down ? "No Internet" : "Up";
      const statusClass = down ? "adapter-status warn" : "adapter-status";
      const rateText = down ? "0 B/s" : formatRate(rates[a.name] || 0);
      const latText = down ? "Timeout" : `${a.latencyMs} ms`;
      const latStyle = down ? "color:var(--amber)" : "";
      const ipBtnLabel = a.checkedIp ? a.checkedIp : "Check IP";
      const capBtnLabel = a.capGb > 0 ? `Cap: ${a.capGb} GB` : "Cap: Off";

      card.innerHTML = `
        <div class="adapter-top">
          <div class="adapter-name">
            <span class="kind-dot" style="background:${a.color}"></span>
            <span>${a.name}</span>
          </div>
          <span class="${statusClass}">${statusText}</span>
        </div>
        <div class="adapter-mid">
          <span class="adapter-rate mono">${rateText}</span>
          <span class="adapter-lat mono" style="${latStyle}">${latText}</span>
        </div>
        <div class="adapter-meta mono">
          <span>${a.ip}</span>
          <span>${a.speed}</span>
        </div>
        ${capHtml}
        <div class="adapter-actions">
          <button class="btn" type="button" data-check-ip="${a.name}" ${down ? "disabled" : ""}>${ipBtnLabel}</button>
          <button class="btn" type="button" data-cycle-cap="${a.name}">${capBtnLabel}</button>
        </div>
      `;
      els.adaptersGrid.appendChild(card);
    }

    // App rows
    els.appsList.innerHTML = "";
    for (const app of state.apps) {
      const down = state.routingEnabled && isAdapterDown(app.lane);
      const row = document.createElement("div");
      row.className = "app-row";

      const subHtml = down
        ? `<div class="app-sub ${app.block ? "blocked" : ""}">${app.block ? "Down • Blocked" : "Down • Using default"}</div>`
        : "";

      const pillsHtml = LANES.map((lane) => {
        const isActive = state.routingEnabled && app.lane === lane;
        return `<button class="lane-pill ${isActive ? "active" : ""}" type="button" data-app="${app.id}" data-lane="${lane}">${lane}</button>`;
      }).join("");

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
          <button class="btn btn-remove" type="button" data-remove-app="${app.id}" aria-label="Remove ${app.name}">✕</button>
        </div>
      `;
      els.appsList.appendChild(row);
    }

    // Active now chips
    els.activeNowWrap.hidden = state.activeNow.length === 0;
    els.activeNowChips.innerHTML = "";
    for (const item of state.activeNow) {
      const chip = document.createElement("div");
      chip.className = "active-chip";
      chip.innerHTML = `
        <span class="app-badge app-badge-sm" style="background:${item.color}">${item.glyph}</span>
        <strong>${item.name}</strong>
        <span class="mono" style="color:var(--text-secondary)">${formatRate(item.rateKbps)}</span>
        <button class="btn btn-primary" type="button" data-add-active="${item.id}" aria-label="Add ${item.name}">+</button>
      `;
      els.activeNowChips.appendChild(chip);
    }

    // Footer stats
    const activeRuleCount = state.routingEnabled
      ? state.apps.filter((a) => a.lane !== "Default").length
      : 0;
    els.footerStats.textContent = state.routingEnabled
      ? `${activeRuleCount} active rules · DNS steered: ${state.dnsSteered}`
      : "Paused";
  }

  // Event delegation for interactive demo
  els.adaptersGrid.addEventListener("click", (e) => {
    const ipBtn = e.target.closest("[data-check-ip]");
    if (ipBtn) {
      const adapter = state.adapters.find((a) => a.name === ipBtn.dataset.checkIp);
      if (adapter) {
        adapter.checkedIp = adapter.publicIp;
        render();
      }
      return;
    }

    const capBtn = e.target.closest("[data-cycle-cap]");
    if (capBtn) {
      const adapter = state.adapters.find((a) => a.name === capBtn.dataset.cycleCap);
      if (adapter) {
        const idx = CAP_STEPS.findIndex((s) => s > adapter.capGb);
        adapter.capGb = idx >= 0 ? CAP_STEPS[idx] : 0;
        if (adapter.capGb > 0 && adapter.usedGb === 0) {
          adapter.usedGb = 0.65;
        }
        if (adapter.capGb === 0) {
          adapter.usedGb = 0;
        }
        render();
      }
    }
  });

  els.appsList.addEventListener("click", (e) => {
    const pill = e.target.closest("[data-lane]");
    if (pill) {
      const app = state.apps.find((a) => a.id === pill.dataset.app);
      if (app) {
        state.routingEnabled = true;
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
      const app = state.apps.find((a) => a.id === childBtn.dataset.toggleChild);
      if (app) {
        app.child = !app.child;
        render();
      }
      return;
    }

    const blockBtn = e.target.closest("[data-toggle-block]");
    if (blockBtn) {
      const app = state.apps.find((a) => a.id === blockBtn.dataset.toggleBlock);
      if (app) {
        app.block = !app.block;
        render();
      }
      return;
    }

    const removeBtn = e.target.closest("[data-remove-app]");
    if (removeBtn) {
      const idx = state.apps.findIndex((a) => a.id === removeBtn.dataset.removeApp);
      if (idx >= 0) {
        const [removed] = state.apps.splice(idx, 1);
        state.activeNow.push({
          id: removed.id,
          name: removed.name,
          glyph: removed.glyph,
          color: removed.color,
          rateKbps: removed.rateKbps
        });
        render();
      }
    }
  });

  els.activeNowChips.addEventListener("click", (e) => {
    const addBtn = e.target.closest("[data-add-active]");
    if (!addBtn) {
      return;
    }
    const idx = state.activeNow.findIndex((a) => a.id === addBtn.dataset.addActive);
    if (idx >= 0) {
      const [item] = state.activeNow.splice(idx, 1);
      state.apps.push({ ...item, lane: "Wi-Fi", child: true, block: false });
      state.dnsSteered += 2;
      render();
    }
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
      els.copyHashBtn.textContent = "Select & Copy";
    }
  });

  // Live GitHub release lookup with graceful static fallback
  async function loadLatestRelease() {
    try {
      const res = await fetch("https://api.github.com/repos/welidwg/LinkSteer/releases/latest", {
        headers: { Accept: "application/vnd.github+json" }
      });
      if (!res.ok) {
        return;
      }
      const data = await res.json();
      const tag = data.tag_name;
      if (!tag) {
        return;
      }

      const assets = Array.isArray(data.assets) ? data.assets : [];
      const exe = assets.find((a) => typeof a.name === "string" && a.name.toLowerCase().endsWith(".exe"));
      const sha = assets.find((a) => typeof a.name === "string" && a.name.toLowerCase().endsWith(".exe.sha256"));

      if (exe && exe.browser_download_url) {
        const sizeMb = exe.size ? ` (${(exe.size / (1024 * 1024)).toFixed(1)} MB)` : "";
        els.downloadBtn.href = exe.browser_download_url;
        els.downloadBtn.textContent = `Download LinkSteer ${tag}${sizeMb}`;
        els.navDownload.href = exe.browser_download_url;
        els.releaseMeta.textContent = `${tag} · Windows 10 / 11 (x64) · Auto-installs .NET 10 Desktop Runtime if missing`;
        els.footerVersion.textContent = tag;
        els.hashCmd.textContent = `Get-FileHash .\\${exe.name} -Algorithm SHA256`;
      }

      if (sha && sha.browser_download_url) {
        els.shaLink.href = sha.browser_download_url;
        els.shaLink.textContent = "Verify .sha256";
      }
    } catch {
      // Keep static fallback links when offline or rate-limited.
    }
  }

  applyTheme(state.theme);
  render();
  loadLatestRelease();
})();
