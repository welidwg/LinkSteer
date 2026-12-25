(() => {
  "use strict";

  const CAP_STEPS = [0, 5, 10, 25, 50];
  const LANES = ["Default", "Ethernet", "Wi-Fi", "Mobile USB"];
  const LANE_COLORS = {
    Default: "#3b82f6",
    Ethernet: "#3b82f6",
    "Wi-Fi": "#8b5cf6",
    "Mobile USB": "#f59e0b"
  };

  const PRESETS = {
    gamer: {
      outage: false,
      lanes: { valorant: "Mobile USB", steam: "Ethernet", brave: "Wi-Fi", discord: "Ethernet" }
    },
    streamer: {
      outage: false,
      lanes: { valorant: "Ethernet", steam: "Wi-Fi", brave: "Wi-Fi", discord: "Mobile USB" }
    },
    outage: {
      outage: true,
      lanes: { valorant: "Mobile USB", steam: "Ethernet", brave: "Wi-Fi", discord: "Ethernet" }
    }
  };

  const reducedMotion = window.matchMedia && window.matchMedia("(prefers-reduced-motion: reduce)").matches;

  const state = {
    theme: localStorage.getItem("ls-theme") === "light" ? "light" : "dark",
    routingEnabled: true,
    ethernetOutage: false,
    activePreset: "gamer",
    dnsSteered: 128,
    adapters: [
      {
        name: "Ethernet",
        color: "#3b82f6",
        latencyMs: 11,
        baseLat: 11,
        ip: "192.168.1.42",
        speed: "1000 Mbps",
        publicIp: "197.7.42.18",
        checkedIp: null,
        capGb: 0,
        usedGb: 0,
        history: [12, 13.4, 13.8, 14.1, 13.9, 14.3, 14.0, 14.2, 13.7, 14.5, 14.1, 14.3, 14.0, 14.2]
      },
      {
        name: "Wi-Fi",
        color: "#8b5cf6",
        latencyMs: 23,
        baseLat: 23,
        ip: "192.168.1.108",
        speed: "866 Mbps",
        publicIp: "105.159.14.92",
        checkedIp: null,
        capGb: 0,
        usedGb: 0,
        history: [1.4, 1.5, 1.7, 1.6, 1.5, 1.8, 1.6, 1.7, 1.9, 1.6, 1.5, 1.7, 1.6, 1.6]
      },
      {
        name: "Mobile USB",
        color: "#f59e0b",
        latencyMs: 36,
        baseLat: 36,
        ip: "172.20.10.2",
        speed: "425 Mbps",
        publicIp: "41.226.88.204",
        checkedIp: null,
        capGb: 10,
        usedGb: 3.4,
        history: [0.35, 0.42, 0.4, 0.46, 0.39, 0.43, 0.41, 0.44, 0.38, 0.42, 0.41, 0.45, 0.4, 0.42]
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
    repoStars: document.getElementById("repo-stars"),
    announceText: document.getElementById("announce-text"),
    flowSvg: document.getElementById("flow-svg"),
    presetTabs: Array.from(document.querySelectorAll("[data-preset]")),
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
    els.themeToggle.textContent = theme === "dark" ? "☀" : "☾";
    renderFlowDiagram();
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
          totals["Wi-Fi"] += app.rateKbps * 0.25;
        }
        continue;
      }
      totals[app.lane] += app.rateKbps;
    }
    return totals;
  }

  function buildSparklinePoints(values) {
    const max = Math.max(...values, 0.25);
    const w = 220;
    const h = 24;
    return values
      .map((v, i) => {
        const x = (i / (values.length - 1)) * w;
        const y = h - 2 - (v / max) * (h - 4);
        return `${x.toFixed(1)},${y.toFixed(1)}`;
      })
      .join(" ");
  }

  function renderFlowDiagram() {
    const appsShown = state.apps.slice(0, 4);
    const appYs = [32, 84, 136, 188];
    const adapterYs = { Ethernet: 46, "Wi-Fi": 110, "Mobile USB": 174 };
    const textCol = state.theme === "dark" ? "#f1f5f9" : "#0f172a";
    const subCol = state.theme === "dark" ? "#94a3b8" : "#475569";
    const nodeFill = state.theme === "dark" ? "#1e2530" : "#ffffff";
    const nodeStroke = state.theme === "dark" ? "#334155" : "#cbd5e1";

    let paths = "";
    let nodes = "";

    // App -> Center -> Adapter curves
    appsShown.forEach((app, idx) => {
      const y1 = appYs[idx];
      const targetLane = isAdapterDown(app.lane) ? (app.block ? null : "Wi-Fi") : (app.lane === "Default" ? "Wi-Fi" : app.lane);
      const col = !state.routingEnabled ? "#64748b" : (targetLane ? LANE_COLORS[targetLane] : "#ef4444");
      const pausedCls = !state.routingEnabled || (isAdapterDown(app.lane) && app.block) ? "paused" : "";
      const slowCls = app.rateKbps < 500 ? "slow" : "";

      const dLeft = `M 192 ${y1} C 310 ${y1}, 330 110, 430 110`;
      paths += `<path class="packet-line-base" d="${dLeft}" />`;
      paths += `<path class="packet-line packet-stream ${slowCls} ${pausedCls}" d="${dLeft}" stroke="${col}" />`;

      if (targetLane) {
        const y2 = adapterYs[targetLane];
        const dRight = `M 530 110 C 630 110, 650 ${y2}, 768 ${y2}`;
        paths += `<path class="packet-line-base" d="${dRight}" />`;
        paths += `<path class="packet-line packet-stream ${slowCls} ${pausedCls}" d="${dRight}" stroke="${col}" />`;
      }

      nodes += `
        <g transform="translate(24, ${y1 - 18})">
          <rect width="168" height="36" rx="9" fill="${nodeFill}" stroke="${nodeStroke}" stroke-width="1.2" />
          <rect x="8" y="8" width="20" height="20" rx="5" fill="${app.color}" />
          <text x="18" y="22" text-anchor="middle" fill="#ffffff" font-size="11" font-weight="700">${app.glyph}</text>
          <text x="37" y="22" fill="${textCol}" font-size="12.5" font-weight="600">${app.name}</text>
        </g>
      `;
    });

    // Center LinkSteer Switch Node
    nodes += `
      <g transform="translate(430, 74)">
        <rect width="100" height="72" rx="14" fill="${nodeFill}" stroke="${state.routingEnabled ? "#06b6d4" : "#f59e0b"}" stroke-width="2" />
        <text x="50" y="34" text-anchor="middle" fill="${textCol}" font-size="12.5" font-weight="700">LinkSteer</text>
        <text x="50" y="51" text-anchor="middle" fill="${subCol}" font-size="10" font-family="JetBrains Mono, monospace">${state.routingEnabled ? "NAT + DNS" : "BYPASS"}</text>
      </g>
    `;

    // Adapter nodes on right
    for (const a of state.adapters) {
      const y = adapterYs[a.name];
      const down = isAdapterDown(a.name);
      nodes += `
        <g transform="translate(768, ${y - 22})">
          <rect width="168" height="44" rx="10" fill="${nodeFill}" stroke="${down ? "#f59e0b" : a.color}" stroke-width="1.5" />
          <circle cx="18" cy="22" r="5" fill="${down ? "#f59e0b" : a.color}" />
          <text x="32" y="20" fill="${textCol}" font-size="12.5" font-weight="700">${a.name}</text>
          <text x="32" y="34" fill="${down ? "#f59e0b" : subCol}" font-size="10" font-family="JetBrains Mono, monospace">${down ? "NO INTERNET" : `${a.latencyMs} ms`}</text>
        </g>
      `;
    }

    els.flowSvg.innerHTML = `${paths}${nodes}`;
  }

  function render() {
    const rates = computeAdapterRates();

    els.routingSwitch.setAttribute("aria-checked", String(state.routingEnabled));
    els.svcDot.classList.toggle("paused", !state.routingEnabled);
    els.svcText.textContent = state.routingEnabled ? "Service connected" : "Routing paused (Panic / Disabled)";
    els.outageToggle.setAttribute("aria-pressed", String(state.ethernetOutage));
    els.outageLabel.textContent = state.ethernetOutage
      ? "Ethernet Outage Active (Restore)"
      : "Simulate Ethernet Outage";
    els.rescueBadge.hidden = !(state.routingEnabled && state.ethernetOutage);

    els.presetTabs.forEach((tab) => {
      tab.setAttribute("aria-pressed", String(tab.dataset.preset === state.activePreset));
    });

    // Adapters
    els.adaptersGrid.innerHTML = "";
    for (const a of state.adapters) {
      const down = isAdapterDown(a.name);
      const card = document.createElement("div");
      card.className = "adapter-card";
      card.dataset.adapterCard = a.name;

      const capPct = a.capGb > 0 ? Math.min(100, Math.round((a.usedGb / a.capGb) * 100)) : 0;
      const capHtml = a.capGb > 0
        ? `<div class="cap-wrap">
             <div class="cap-meta mono">
               <span>${a.usedGb.toFixed(2)} / ${a.capGb} GB</span>
               <span style="color:var(--purple);font-weight:700">${capPct}%</span>
             </div>
             <div class="cap-track"><div class="cap-fill" style="width:${capPct}%"></div></div>
           </div>`
        : "";

      const statusText = down ? "No Internet" : "Up";
      const rateText = down ? "0 B/s" : formatRate(rates[a.name] || 0);
      const latText = down ? "Timeout" : `${a.latencyMs} ms`;
      const pts = buildSparklinePoints(down ? a.history.map(() => 0) : a.history);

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
          <span class="adapter-lat mono" data-lat-val="${a.name}" style="${down ? "color:var(--amber)" : ""}">${latText}</span>
        </div>
        <svg class="sparkline" viewBox="0 0 220 24" preserveAspectRatio="none" aria-hidden="true">
          <polyline data-spark="${a.name}" fill="none" stroke="${down ? "#f59e0b" : a.color}" stroke-width="2" stroke-linecap="round" stroke-linejoin="round" points="${pts}" />
        </svg>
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

    // Apps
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

    // Active now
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

    const activeCount = state.routingEnabled ? state.apps.filter((a) => a.lane !== "Default").length : 0;
    els.footerStats.textContent = state.routingEnabled
      ? `${activeCount} active rules · DNS steered: ${state.dnsSteered}`
      : "Paused";

    renderFlowDiagram();
  }

  // Smooth telemetry update without rebuilding DOM (never interrupts clicks)
  function tickTelemetry() {
    if (document.hidden || reducedMotion || !state.routingEnabled) {
      return;
    }
    const rates = computeAdapterRates();
    for (const a of state.adapters) {
      const down = isAdapterDown(a.name);
      const baseMbps = (rates[a.name] || 0) / 1024;
      const jitter = down ? 0 : (Math.random() - 0.5) * 0.08 * Math.max(baseMbps, 0.2);
      const nextMbps = down ? 0 : Math.max(0, baseMbps + jitter);
      a.history.shift();
      a.history.push(nextMbps);
      a.latencyMs = down ? -1 : Math.max(6, a.baseLat + Math.round((Math.random() - 0.5) * 3));

      const rateEl = els.adaptersGrid.querySelector(`[data-rate-val="${a.name}"]`);
      const latEl = els.adaptersGrid.querySelector(`[data-lat-val="${a.name}"]`);
      const sparkEl = els.adaptersGrid.querySelector(`[data-spark="${a.name}"]`);
      if (rateEl) {
        rateEl.textContent = down ? "0 B/s" : formatRate(nextMbps * 1024);
      }
      if (latEl && !down) {
        latEl.textContent = `${a.latencyMs} ms`;
      }
      if (sparkEl) {
        sparkEl.setAttribute("points", buildSparklinePoints(a.history));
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
        a.usedGb = a.capGb > 0 ? Math.max(a.usedGb, 0.65) : 0;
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
      els.copyHashBtn.textContent = "Copied ✓";
      setTimeout(() => {
        els.copyHashBtn.textContent = "Copy";
      }, 1600);
    } catch {
      els.copyHashBtn.textContent = "Select & Copy";
    }
  });

  // Mouse-tracking spotlight on bento cards
  document.querySelectorAll(".bento-card").forEach((card) => {
    card.addEventListener("mousemove", (e) => {
      const rect = card.getBoundingClientRect();
      card.style.setProperty("--mx", `${e.clientX - rect.left}px`);
      card.style.setProperty("--my", `${e.clientY - rect.top}px`);
    });
  });

  // Scroll reveal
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
      { threshold: 0.12 }
    );
    document.querySelectorAll(".reveal").forEach((el) => io.observe(el));
  } else {
    document.querySelectorAll(".reveal").forEach((el) => el.classList.add("is-visible"));
  }

  // Live GitHub release & star counter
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
          els.announceText.textContent = `LinkSteer ${tag} is live — Per-Adapter DNS Steering & Dark Slate UI`;
          els.footerVersion.textContent = tag;
        }
        if (exe && exe.browser_download_url) {
          const sizeMb = exe.size ? ` (${(exe.size / (1024 * 1024)).toFixed(1)} MB)` : "";
          els.downloadBtn.href = exe.browser_download_url;
          els.downloadBtnText.textContent = `Download LinkSteer ${tag}${sizeMb}`;
          els.ctaDownloadBtn.href = exe.browser_download_url;
          els.ctaDownloadBtn.textContent = `Download LinkSteer ${tag}`;
          els.navDownload.href = exe.browser_download_url;
          els.releaseMeta.textContent = `${tag} · Windows 10 / 11 (x64) · Auto-installs .NET 10 Runtime if missing · Free & GPL-3.0`;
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
          els.repoStars.textContent = `★ ${repo.stargazers_count}`;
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
    setInterval(tickTelemetry, 1500);
  }
})();
