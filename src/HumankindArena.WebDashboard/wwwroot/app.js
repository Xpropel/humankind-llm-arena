(() => {
  'use strict';

  // ==================== DYNAMIC EMPIRES, AFFINITIES, DISTRICTS & RESOURCES ====================
  const FALLBACK_EMPIRE_HEX = ['#4767D9', '#FB9F4B', '#BA3185', '#BED24B', '#2AA198', '#E05252', '#8E5CE6', '#4E9A51'];

  function parseHexRgb(hex) {
    const h = String(hex || '').trim().replace(/^#/, '');
    if (!/^[0-9a-f]{6}$/i.test(h)) return [120, 92, 50];
    return [parseInt(h.slice(0, 2), 16), parseInt(h.slice(2, 4), 16), parseInt(h.slice(4, 6), 16)];
  }

  function rgbToHex(r, g, b) {
    const c = v => Math.max(0, Math.min(255, Math.round(v))).toString(16).padStart(2, '0');
    return `#${c(r)}${c(g)}${c(b)}`;
  }

  function relLuminance(r, g, b) {
    const lin = v => { const s = v / 255; return s <= 0.03928 ? s / 12.92 : Math.pow((s + 0.055) / 1.055, 2.4); };
    return 0.2126 * lin(r) + 0.7152 * lin(g) + 0.0722 * lin(b);
  }

  function darkenToLuminance(rgb, maxLum) {
    let [r, g, b] = rgb;
    for (let step = 0; step < 18 && relLuminance(r, g, b) > maxLum; step++) {
      r *= 0.88; g *= 0.88; b *= 0.88;
    }
    return [Math.round(r), Math.round(g), Math.round(b)];
  }

  function buildDynamicEmpireStyle(idx, liveEmp) {
    const rawHex = (liveEmp?.primaryColor && /^#?[0-9a-f]{6}$/i.test(liveEmp.primaryColor))
      ? ('#' + liveEmp.primaryColor.replace(/^#/, '').toUpperCase())
      : FALLBACK_EMPIRE_HEX[((idx % FALLBACK_EMPIRE_HEX.length) + FALLBACK_EMPIRE_HEX.length) % FALLBACK_EMPIRE_HEX.length];
    const rgb = parseHexRgb(rawHex);
    // Border: deep enough to stay razor-sharp on light editorial map (critical for bright lime #BED24B / orange #FB9F4B)
    const borderRgb = darkenToLuminance(rgb, 0.30);
    // UI Ink: WCAG AA readable against #ffffff white cards & charts while preserving authentic hue
    const inkRgb = darkenToLuminance(rgb, 0.22);
    const darkRgb = [rgb[0] * 0.52, rgb[1] * 0.52, rgb[2] * 0.52];
    const lightRgb = [rgb[0] * 0.14 + 255 * 0.86, rgb[1] * 0.14 + 255 * 0.86, rgb[2] * 0.14 + 255 * 0.86];

    const liveName = (liveEmp?.currentFactionLocalizedName || liveEmp?.empireName || '').trim();
    return {
      idx,
      short: liveName || `Empire #${idx}`,
      persona: liveEmp?.personaName || '',
      eraIndex: liveEmp?.eraIndex ?? null,
      rawHex,
      rgb,
      color: rgbToHex(...inkRgb),
      border: rgbToHex(...borderRgb),
      darkBorder: rgbToHex(...darkRgb),
      light: rgbToHex(...lightRgb),
      fill: `rgba(${rgb[0]}, ${rgb[1]}, ${rgb[2]}, 0.16)`,
      fogFill: `rgba(${rgb[0]}, ${rgb[1]}, ${rgb[2]}, 0.08)`
    };
  }

  function syncDynamicEmpiresFromList(emps) {
    if (!Array.isArray(emps)) return;
    let colorChanged = false;
    for (const e of emps) {
      const prev = state.dynamicEmpires.get(e.empireIndex);
      const next = buildDynamicEmpireStyle(e.empireIndex, e);
      if (!prev || prev.rawHex !== next.rawHex || prev.short !== next.short) {
        if (!prev || prev.rawHex !== next.rawHex) colorChanged = true;
        state.dynamicEmpires.set(e.empireIndex, next);
      }
    }
    if (colorChanged) {
      state.outpostPatterns.clear();
      state.empireGeomDirty = true;
      markMapDirty();
    }
  }

  function syncDynamicEmpires(dash) {
    if (!dash) return;
    const emps = dash.empires || [];
    if (!state.replayMode) {
      syncDynamicEmpiresFromList(emps);
    }

    // Ensure selectedEmp always points to a valid live empire
    if (emps.length > 0 && !emps.some(e => e.empireIndex === state.selectedEmp)) {
      state.selectedEmp = emps[0].empireIndex;
    }
  }

  function getActiveEmpires() {
    if (state.replayMode && state.replayFrame) return state.replayFrame.empires || [];
    return state.dashboard?.empires || [];
  }

  function getActiveSettlements() {
    if (state.replayMode && state.replayFrame) return state.replayFrame.settlements || [];
    return state.dashboard?.worldEntities?.settlements || [];
  }

  function getActiveDistricts() {
    if (state.replayMode && state.replayFrame) return state.replayFrame.districts || [];
    return state.dashboard?.worldEntities?.districts || [];
  }

  function getActiveArmies() {
    if (state.replayMode && state.replayFrame) return state.replayFrame.armies || [];
    return state.dashboard?.worldEntities?.armies || [];
  }

  function getActiveEmpireIds() {
    const ids = new Set();
    for (const e of getActiveEmpires()) ids.add(e.empireIndex);
    if (ids.size === 0 && state.cells) {
      for (const c of state.cells) if (c.owner >= 0) ids.add(c.owner);
    }
    return Array.from(ids).sort((a, b) => a - b);
  }

  const AFFINITY_LABELS = {
    Scientist: 'Scientist', Merchant: 'Merchant', Builder: 'Builder', Farmer: 'Agrarian',
    Agrarian: 'Agrarian', Expansionist: 'Expansionist', Aesthete: 'Aesthete', Cultural: 'Aesthete',
    Militarist: 'Militarist', Warmonger: 'Militarist', Diplomat: 'Diplomat'
  };

  const TERRAIN_LABELS = {
    forest: 'Forest', woodland: 'Woodland', prairie: 'Prairie', drygrass: 'Dry grass',
    rockyfield: 'Rocky field', stonefield: 'Stone field', rockyforest: 'Rocky forest',
    desert: 'Desert', sand: 'Sand dunes', sterile: 'Barren land', wasteland: 'Wasteland',
    mountain: 'Mountain', mountains: 'Mountains',
    coastalwater: 'Coastal water', ocean: 'Ocean', lake: 'Lake', arctic: 'Arctic',
    unexploredsea: 'Unexplored sea', unexploredland: 'Unexplored land'
  };

  const RESOURCE_NAMES = {
    Strategic01: 'Horses', Strategic02: 'Copper', Strategic03: 'Iron', Strategic04: 'Coal',
    Strategic05: 'Saltpeter', Strategic06: 'Oil', Strategic07: 'Aluminum', Strategic08: 'Uranium',
    Resource01: 'Horses', Resource02: 'Copper', Resource03: 'Iron', Resource04: 'Coal',
    Resource05: 'Saltpeter', Resource06: 'Oil', Resource07: 'Aluminum', Resource08: 'Uranium',
    Luxury01: 'Pearls', Luxury02: 'Ambergris',
    Luxury11: 'Salt', Luxury12: 'Sage', Luxury13: 'Coffee', Luxury14: 'Tea',
    Luxury15: 'Saffron', Luxury16: 'Dye', Luxury17: 'Ebony', Luxury18: 'Marble',
    Luxury19: 'Obsidian', Luxury20: 'Silk', Luxury21: 'Incense', Luxury22: 'Porcelain',
    Luxury23: 'Pearls', Luxury24: 'Gold', Luxury25: 'Gemstones', Luxury26: 'Ambergris',
    Luxury27: 'Papyrus', Luxury28: 'Lead', Luxury29: 'Mercury', Luxury30: 'Silver',
    Luxury31: 'Weapons', Luxury32: 'Pharmaceuticals', Luxury33: 'Salted beef', Luxury34: 'Paper'
  };

  const CONSTRUCTIBLE_NAMES = {
    Extension_Base_Food: 'Farmers Quarter (Food)',
    Extension_Base_Industry: 'Makers Quarter (Industry)',
    Extension_Base_Money: 'Market Quarter (Money)',
    Extension_Base_Science: 'Research Quarter (Science)',
    Extension_Base_PublicOrder: 'Commons Quarter (Stability)',
    Extension_Base_Military: 'Garrison',
    Extension_Base_Luxury: 'Artisans Quarter (luxury)',
    Extension_Base_Strategic01: 'Horse ranch',
    Extension_Base_Strategic02: 'Copper mine',
    Extension_Base_Strategic03: 'Iron mine',
    Extension_Base_Strategic04: 'Coal mine',
    Extension_Base_Strategic05: 'Saltpeter mine',
    Extension_Base_Strategic06: 'Oil well',
    Extension_Base_Strategic07: 'Aluminum mine',
    Extension_Base_Strategic08: 'Uranium mine',
    Extension_Era1_Babylon: 'Astronomy House (emblematic)',
    Extension_Era1_EgyptianKingdom: 'Egyptian Pyramid (emblematic)',
    Extension_Era1_Nubia: 'Meroë Pyramid (emblematic)',
    Extension_Era1_HarappanCivilization: 'Canal Network (emblematic)'
  };

  // Bespoke Editorial Visual Profiles for All 32 HUMANKIND Strategic & Luxury Resources
  const RESOURCE_PROFILES = {
    // ---- 8 Strategic Resources ----
    Strategic01: { glyph: 'res_horse',     tag: 'Horses',   wildTag: 'Horses', fill: '#f5e4cf', stroke: '#b87333', ink: '#6b3a0e', hatch: 'diagR' },
    Strategic02: { glyph: 'res_pickaxe',   tag: 'Copper',   wildTag: 'Copper',   fill: '#f7e1d3', stroke: '#c46a3b', ink: '#7c3412', hatch: 'diagL' },
    Strategic03: { glyph: 'res_anvil',     tag: 'Iron',   wildTag: 'Iron',   fill: '#e2e8f0', stroke: '#60748a', ink: '#263547', hatch: 'diagL' },
    Strategic04: { glyph: 'res_coal',      tag: 'Coal',   wildTag: 'Coal',   fill: '#e6e4e1', stroke: '#6e6a63', ink: '#2b2926', hatch: 'diagL' },
    Strategic05: { glyph: 'res_saltpeter', tag: 'Saltpeter',   wildTag: 'Saltpeter', fill: '#f7efd6', stroke: '#bfa042', ink: '#6e560e', hatch: 'dots'  },
    Strategic06: { glyph: 'res_oil',       tag: 'Oil',   wildTag: 'Oil', fill: '#dce9ed', stroke: '#467a8a', ink: '#1a4552', hatch: 'diagR' },
    Strategic07: { glyph: 'res_aluminum',  tag: 'Aluminum',   wildTag: 'Aluminum',   fill: '#e6eff6', stroke: '#688da8', ink: '#284861', hatch: 'grid'  },
    Strategic08: { glyph: 'res_uranium',   tag: 'Uranium',   wildTag: 'Uranium',   fill: '#e3f2db', stroke: '#5a9c36', ink: '#25590b', hatch: 'ring'  },

    // ---- 24 Luxury Resources ----
    Luxury01:    { glyph: 'res_pearl',     tag: 'Pearls',   wildTag: 'Pearls',   fill: '#dff4f2', stroke: '#45a199', ink: '#135c55', hatch: 'dots'  },
    Luxury02:    { glyph: 'res_ambergris', tag: 'Ambergris', wildTag: 'Ambergris', fill: '#dff0f6', stroke: '#4a90b0', ink: '#164e68', hatch: 'none'  },
    Luxury11:    { glyph: 'res_salt',      tag: 'Salt',   wildTag: 'Salt',     fill: '#edf4f7', stroke: '#7aa0b3', ink: '#335566', hatch: 'dots'  },
    Luxury12:    { glyph: 'res_herb',      tag: 'Sage', wildTag: 'Sage', fill: '#dff0e2', stroke: '#549e67', ink: '#1c5e2f', hatch: 'diagL' },
    Luxury13:    { glyph: 'res_coffee',    tag: 'Coffee',   wildTag: 'Coffee',   fill: '#f2e4d7', stroke: '#9e663b', ink: '#593315', hatch: 'dots'  },
    Luxury14:    { glyph: 'res_tea',       tag: 'Tea',   wildTag: 'Tea',     fill: '#ddf0dc', stroke: '#589e54', ink: '#1f5c1c', hatch: 'diagL' },
    Luxury15:    { glyph: 'res_blossom',   tag: 'Saffron', wildTag: 'Saffron', fill: '#fde3d7', stroke: '#d9653b', ink: '#8c2f0e', hatch: 'dots'  },
    Luxury16:    { glyph: 'res_dye',       tag: 'Dye',   wildTag: 'Dye',   fill: '#ece1fa', stroke: '#875ac9', ink: '#482082', hatch: 'dots'  },
    Luxury17:    { glyph: 'res_timber',    tag: 'Ebony',   wildTag: 'Ebony', fill: '#ebe1d6', stroke: '#8c6645', ink: '#4a301a', hatch: 'diagR' },
    Luxury18:    { glyph: 'res_marble',    tag: 'Marble', wildTag: 'Marble', fill: '#f1ede6', stroke: '#948675', ink: '#4d4235', hatch: 'grid'  },
    Luxury19:    { glyph: 'res_obsidian',  tag: 'Obsidian', wildTag: 'Obsidian', fill: '#e4e4ec', stroke: '#63637d', ink: '#26263b', hatch: 'diagL' },
    Luxury20:    { glyph: 'res_silk',      tag: 'Silk',   wildTag: 'Silk',   fill: '#fae0ee', stroke: '#c75894', ink: '#7d1c51', hatch: 'diagR' },
    Luxury21:    { glyph: 'res_incense',   tag: 'Incense',   wildTag: 'Incense',   fill: '#faead7', stroke: '#c97e3a', ink: '#7c400b', hatch: 'dots'  },
    Luxury22:    { glyph: 'res_porcelain', tag: 'Porcelain',   wildTag: 'Porcelain',   fill: '#dff0f7', stroke: '#4993b8', ink: '#145373', hatch: 'ring'  },
    Luxury23:    { glyph: 'res_pearl',     tag: 'Pearls',   wildTag: 'Pearls',   fill: '#dff4f2', stroke: '#45a199', ink: '#135c55', hatch: 'dots'  },
    Luxury24:    { glyph: 'res_bullion',   tag: 'Gold',   wildTag: 'Gold',   fill: '#fcf0c2', stroke: '#cfa01e', ink: '#785304', hatch: 'ring'  },
    Luxury25:    { glyph: 'res_gem',       tag: 'Gemstones',   wildTag: 'Gemstones',   fill: '#fadce6', stroke: '#cf537c', ink: '#881337', hatch: 'ring'  },
    Luxury26:    { glyph: 'res_ambergris', tag: 'Ambergris', wildTag: 'Ambergris', fill: '#dff0f6', stroke: '#4a90b0', ink: '#164e68', hatch: 'none'  },
    Luxury27:    { glyph: 'res_papyrus',   tag: 'Papyrus', wildTag: 'Papyrus', fill: '#f5efd9', stroke: '#b39a54', ink: '#665218', hatch: 'grid'  },
    Luxury28:    { glyph: 'res_lead',      tag: 'Lead',   wildTag: 'Lead',     fill: '#e5e8ec', stroke: '#6c7a89', ink: '#2e3a46', hatch: 'diagL' },
    Luxury29:    { glyph: 'res_mercury',   tag: 'Mercury',   wildTag: 'Mercury',   fill: '#eae5f7', stroke: '#7b6cb8', ink: '#3c2e78', hatch: 'ring'  },
    Luxury30:    { glyph: 'res_bullion',   tag: 'Silver',   wildTag: 'Silver',   fill: '#eceff3', stroke: '#7e8c9c', ink: '#374151', hatch: 'ring'  },
    Luxury31:    { glyph: 'military',      tag: 'Weapons',   wildTag: 'Weapons',   fill: '#e2e8f0', stroke: '#64748b', ink: '#334155', hatch: 'diagL' },
    Luxury32:    { glyph: 'res_herb',      tag: 'Pharma',   wildTag: 'Pharmaceuticals', fill: '#dff2ec', stroke: '#4a9c82', ink: '#165944', hatch: 'dots'  },
    Luxury33:    { glyph: 'res_salt',      tag: 'Beef',   wildTag: 'Salted beef', fill: '#fae5dc', stroke: '#c76746', ink: '#7a2c12', hatch: 'dots'  },
    Luxury34:    { glyph: 'res_papyrus',   tag: 'Paper',   wildTag: 'Paper',   fill: '#f5f0e1', stroke: '#a89464', ink: '#594820', hatch: 'grid'  }
  };

  function getResourceProfile(resCodeOrDef) {
    if (!resCodeOrDef) return null;
    const raw = typeof resCodeOrDef === 'string'
      ? resCodeOrDef
      : (resCodeOrDef.ResourceName || resCodeOrDef.ResourceId || '');
    if (RESOURCE_PROFILES[raw]) return RESOURCE_PROFILES[raw];
    // Handle Resource01..08 aliases -> Strategic01..08
    const mRes = /^resource0([1-8])$/i.exec(raw);
    if (mRes) return RESOURCE_PROFILES[`Strategic0${mRes[1]}`];
    // Handle Extension_Base_Strategic01..08
    const mExt = /strategic0([1-8])/i.exec(raw);
    if (mExt) return RESOURCE_PROFILES[`Strategic0${mExt[1]}`];
    const mLux = /luxury(\d{2})/i.exec(raw);
    if (mLux && RESOURCE_PROFILES[`Luxury${mLux[1]}`]) return RESOURCE_PROFILES[`Luxury${mLux[1]}`];
    return null;
  }

  const TOOLS = {
    move_army:        { glyph: 'move',    label: 'Move army', short: 'Move', core: true },
    auto_explore:     { glyph: 'compass', label: 'Auto-explore', short: 'Explore', core: true },
    attack:           { glyph: 'sword',   label: 'Attack', short: 'Attack', core: true },
    battle_command:   { glyph: 'shield',  label: 'Battle order', short: 'Battle', core: true },
    siege_command:    { glyph: 'shield',  label: 'Siege order', short: 'Siege', core: true },
    army_transfer:    { glyph: 'flag',    label: 'Transfer units', short: 'Transfer', core: true },
    army_upkeep:      { glyph: 'camp',    label: 'Army upkeep', short: 'Upkeep', core: true },
    city_queue:       { glyph: 'build',   label: 'City queue', short: 'Build', core: true },
    city_buyout:      { glyph: 'coin',    label: 'City buyout', short: 'Buyout', core: true },
    city_workers:     { glyph: 'grain',   label: 'Assign workers', short: 'Workers', core: true },
    develop_deposit:  { glyph: 'pick',    label: 'Develop deposit', short: 'Extract', core: true },
    found_outpost:    { glyph: 'flag',    label: 'Found outpost', short: 'Settle', core: true },
    upgrade_outpost:  { glyph: 'crown',   label: 'Upgrade outpost', short: 'Upgrade', core: true },
    attach_outpost:   { glyph: 'link',    label: 'Attach outpost', short: 'Attach', core: true },
    detach_territory: { glyph: 'link',    label: 'Detach territory', short: 'Detach', core: true },
    research_queue:   { glyph: 'book',    label: 'Research queue', short: 'Research', core: true },
    enact_civic:      { glyph: 'scale',   label: 'Enact civic', short: 'Enact', core: true },
    repeal_civic:     { glyph: 'scale',   label: 'Repeal civic', short: 'Repeal', core: true },
    pick_tenet:       { glyph: 'star',    label: 'Choose tenet', short: 'Tenet', core: true },
    adopt_religion:   { glyph: 'star',    label: 'Adopt religion', short: 'Convert', core: true },
    use_affinity:     { glyph: 'spark',   label: 'Use affinity', short: 'Affinity', core: true },
    advance_era:      { glyph: 'crown',   label: 'Advance era', short: 'Advance', core: true },
    claim_wonder:     { glyph: 'crown',   label: 'Claim wonder', short: 'Wonder', core: true },
    resolve_event:    { glyph: 'scroll',  label: 'Resolve event', short: 'Event', core: true },
    diplomacy:        { glyph: 'diplo',   label: 'Diplomacy', short: 'Talks', core: true },
    send_message:     { glyph: 'mail',    label: 'Send message', short: 'Message', core: true },
    trade_buy:        { glyph: 'coin',    label: 'Trade purchase', short: 'Trade', core: true },
    grievance:        { glyph: 'alert',   label: 'Manage grievances', short: 'Grievance', core: true },
    minor_action:     { glyph: 'diplo',   label: 'Independent people', short: 'Minor', core: true },
    save_notes:       { glyph: 'quill',   label: 'Save notes', short: 'Notes', core: true },
    end_turn:         { glyph: 'check',   label: 'End turn', short: 'End', core: true },
    send_feedback:    { glyph: 'alert',   label: 'Send feedback', short: 'Feedback', core: true },
    view_panel:       { glyph: 'eye',     label: 'View panel', short: 'Panel', core: false },
    map_hex:          { glyph: 'eye',     label: 'Inspect hex', short: 'Hex', core: false },
    map_city:         { glyph: 'eye',     label: 'Preview sites', short: 'Sites', core: false },
    map_route:        { glyph: 'compass', label: 'Check route', short: 'Route', core: false },
    map_pins:         { glyph: 'eye',     label: 'Find map pins', short: 'Pins', core: false },
    map_atlas:        { glyph: 'eye',     label: 'View atlas', short: 'Atlas', core: false },
    read_manual:      { glyph: 'book',    label: 'Read manual', short: 'Manual', core: false }
  };

  function empStyle(idx) {
    const dyn = state.dynamicEmpires?.get(idx);
    if (dyn) return dyn;
    return buildDynamicEmpireStyle(idx, null);
  }

  function toolMeta(name) {
    return TOOLS[name] || { glyph: 'spark', label: name || 'Action', short: (name || 'Action').slice(0, 4), core: true };
  }

  function compactDistrictTag(rawName, fallback) {
    const s = (rawName || fallback || '').trim().replace(/\u533a$/, '');
    if (!s) return '';
    // Keep concise CJK (<=3) or compact English abbreviation (<=6) so text always fits gracefully inside a hex
    if (/[\u4e00-\u9fa5]/.test(s)) return s.slice(0, 3);
    const words = s.split(/\s+/).filter(w => !/^(of|the|at|de|del|our)$/i.test(w));
    const head = words[0] || s;
    return head.length <= 7 ? head : head.slice(0, 6);
  }

  function classifyDistrict(d) {
    if (!d) return null;
    if (d.isExploitation) {
      return { kind: 'exploitation', glyph: null, catLabel: 'Exploitation', short: 'Land', fill: null, stroke: 'rgba(100, 116, 139, 0.24)', ink: '#64748b' };
    }
    const def = (d.definitionName || '').toLowerCase();
    const nm = (d.name || '').toLowerCase();
    if (def === 'ruin' || (d.type || '').toLowerCase() === 'ruin') {
      return { kind: 'ruin', glyph: 'ruin', catLabel: 'Ruins', short: 'Ruins', mapTag: 'Ruins', fill: '#eae7e1', stroke: '#9c9488', ink: '#575148', hatch: 'none' };
    }
    if (def.includes('artificialwonder') || def.includes('wonder')) {
      return { kind: 'wonder', glyph: 'wonder', catLabel: 'World Wonder', short: 'Wonder', mapTag: compactDistrictTag(d.name, 'Wonder'), fill: '#fdf2cc', stroke: '#c9921a', ink: '#734b04', hatch: 'ring' };
    }
    if (def.includes('holysite')) {
      return { kind: 'holysite', glyph: 'holysite', catLabel: 'Holy Site', short: 'Holy', mapTag: 'Holy', fill: '#e8e6fc', stroke: '#6b65cc', ink: '#322c85', hatch: 'ring' };
    }
    if (def.includes('citycenter')) {
      return { kind: 'citycenter', glyph: 'citycenter', catLabel: 'City center', short: 'City', mapTag: '', fill: '#f6ebd2', stroke: '#b8892d', ink: '#6e4b0c', hatch: 'ring' };
    }
    if (def.includes('administrative') || d.isAdministrative) {
      return { kind: 'admin', glyph: 'admin', catLabel: 'Administrative center', short: 'Admin', mapTag: 'Admin', fill: '#eeeae0', stroke: '#9c8e7b', ink: '#574c3f', hatch: 'none' };
    }
    if (def.includes('harbour') || def.includes('harbor')) {
      return { kind: 'harbor', glyph: 'harbor', catLabel: 'Harbor', short: 'Port', mapTag: 'Port', fill: '#d7eff5', stroke: '#3b8ead', ink: '#11506b', hatch: 'none' };
    }
    if (def.includes('villagecenter') || def.includes('hamlet')) {
      return { kind: 'hamlet', glyph: 'hamlet', catLabel: 'Hamlet', short: 'Hamlet', mapTag: 'Hamlet', fill: '#f4ebd9', stroke: '#a88246', ink: '#5e4518', hatch: 'dots' };
    }
    if (def.includes('base_food')) {
      return { kind: 'food', glyph: 'food', catLabel: 'Farmers Quarter', short: 'Food', mapTag: 'Farm', fill: '#dcefd6', stroke: '#6ab05a', ink: '#23631b', hatch: 'diagL' };
    }
    if (def.includes('base_industry')) {
      return { kind: 'industry', glyph: 'industry', catLabel: 'Makers Quarter', short: 'Industry', mapTag: 'Ind.', fill: '#fbe2d0', stroke: '#db793b', ink: '#8c380a', hatch: 'diagR' };
    }
    if (def.includes('base_money')) {
      return { kind: 'money', glyph: 'money', catLabel: 'Market Quarter', short: 'Market', mapTag: 'Trade', fill: '#fbf0c9', stroke: '#d6a72c', ink: '#7d5605', hatch: 'dots' };
    }
    if (def.includes('base_science')) {
      return { kind: 'science', glyph: 'science', catLabel: 'Research Quarter', short: 'Science', mapTag: 'Sci.', fill: '#d8eefb', stroke: '#459fd6', ink: '#0b5582', hatch: 'grid' };
    }
    if (def.includes('strategic') || def.includes('luxury')) {
      const isStrat = def.includes('strategic');
      const cell = (state.cells && d.col >= 0 && d.row >= 0) ? state.cells[d.row * state.ww + d.col] : null;
      const prof = getResourceProfile(cell?.deposit) || getResourceProfile(d.definitionName);
      if (prof) {
        return {
          kind: 'extractor',
          glyph: prof.glyph,
          catLabel: isStrat ? `Strategic resource · ${prof.tag}` : `Luxury resource · ${prof.tag}`,
          short: prof.tag,
          mapTag: prof.tag,
          fill: prof.fill,
          stroke: prof.stroke,
          ink: prof.ink,
          hatch: prof.hatch
        };
      }
      return {
        kind: 'extractor',
        glyph: isStrat ? 'res_pickaxe' : 'res_gem',
        catLabel: isStrat ? 'Strategic resource district' : 'Artisans Quarter',
        short: isStrat ? 'Mine' : 'Workshop',
        mapTag: isStrat ? 'Mine' : 'Craft',
        fill: isStrat ? '#fadad6' : '#fadce4',
        stroke: isStrat ? '#d46159' : '#d45d79',
        ink: isStrat ? '#881b1b' : '#881337',
        hatch: 'diagL'
      };
    }
    if (def.includes('military') || def.includes('garrison') || def.includes('airfield') || def.includes('airport')) {
      return { kind: 'military', glyph: 'military', catLabel: 'Garrison', short: 'Fort', mapTag: 'Fort', fill: '#e2e8f0', stroke: '#7689a1', ink: '#334155', hatch: 'none' };
    }
    if (def.includes('publicorder')) {
      return { kind: 'commons', glyph: 'commons', catLabel: 'Commons Quarter', short: 'Civic', mapTag: 'Civic', fill: '#ede3fc', stroke: '#9466de', ink: '#512296', hatch: 'ring' };
    }
    // Bespoke Civilization Emblematic Quarters across All Eras (1..6)
    let embGlyph = 'emblematic';
    if (def.includes('babylon') || nm.includes('\u5929\u6587') || nm.includes('astronomy')) embGlyph = 'emb_observatory';
    else if (def.includes('harappa') || def.includes('khmer') || nm.includes('\u8fd0\u6cb3') || nm.includes('baray')) embGlyph = 'emb_canal';
    else if (def.includes('carthage') || def.includes('phoenicia') || def.includes('norsemen') || nm.includes('cothon')) embGlyph = 'harbor';
    else if (def.includes('holland') || def.includes('ghana') || nm.includes('warehouse') || nm.includes('market')) embGlyph = 'money';
    else if (def.includes('ming') || nm.includes('teahouse')) embGlyph = 'res_tea';
    else if (def.includes('mughal') || def.includes('ottoman') || def.includes('umayyad') || nm.includes('masjid')) embGlyph = 'emb_dome';
    else if (def.includes('england') || def.includes('stronghold') || def.includes('teuton')) embGlyph = 'military';
    else if (def.includes('celtic') || nm.includes('nemeton')) embGlyph = 'res_herb';
    else if (def.includes('egypt') || def.includes('nubia') || def.includes('maya') || def.includes('aztec') || nm.includes('\u91d1\u5b57\u5854')) embGlyph = 'emb_pyramid';

    const cleanShort = compactDistrictTag(d.name, 'Unique');
    return {
      kind: 'emblematic',
      glyph: embGlyph,
      catLabel: 'Emblematic district',
      short: cleanShort,
      mapTag: cleanShort,
      fill: '#eae0fb',
      stroke: '#8b5cf6',
      ink: '#4c1d95',
      hatch: 'ring'
    };
  }

  function resolveResourceName(resCode) {
    if (!resCode) return '';
    const code = typeof resCode === 'string' ? resCode : (resCode.ResourceName || resCode.ResourceId || '');
    const dict = state.dashboard?.worldEntities?.resourceNames || {};
    return dict[code] || RESOURCE_NAMES[code] || code;
  }

  function resolveConstructibleName(defName) {
    if (!defName) return '';
    if (CONSTRUCTIBLE_NAMES[defName]) return CONSTRUCTIBLE_NAMES[defName];
    if (defName.startsWith('Infrastructure_')) return 'City infrastructure (' + defName.split('_').slice(-2).join('_') + ')';
    if (defName.includes('Unit_')) return 'Unit (' + defName.split('_').pop() + ')';
    if (defName.startsWith('Technology_')) return 'Technology (' + defName.split('_').pop() + ')';
    return defName;
  }

  // ==================== GLOBAL STATE ====================
  const HEX_R = 16;
  const SQRT3 = Math.sqrt(3);

  const state = {
    runId: '',
    autoSync: true,
    syncInFlight: false,
    dashboard: null,
    worldMap: null,
    mapExploredCount: 0,
    lastMapTurn: -1,
    lastCompletedTurns: -1,
    telegrams: [],
    loadedTelegramCount: -1,
    telegramsFetching: null,
    telegramKey: '',
    telegramPageKey: '',
    telegramPage: 0,
    feedbacks: [],
    loadedFeedbackCount: -1,
    feedbacksFetching: false,
    turnHistory: [],
    loadedTurnHistoryCount: -1,
    turnHistoryFetching: false,
    cells: null,
    ww: 76,
    wh: 43,
    dynamicEmpires: new Map(),      // empIdx -> live dynamic style & name from Humankind.exe
    sigEmpireSelectors: '',
    territories: new Map(),
    activeTerritoryOwners: new Map(), // terrIdx -> ownerEmpIdx (synced to Live or Replay turn)
    districtsByHex: new Map(),        // "col,row" -> district obj
    constructionsByHex: new Map(),    // "col,row" -> construction queue item
    armiesByHex: new Map(),           // "col,row" -> army obj

    // Three-Tier Offscreen Architecture (0ms Static Terrain + Split Urban/Empire Dirty Flags + Demand-Driven Smart Loop!)
    offscreenBaseCanvas: document.createElement('canvas'),    // Static ocean, biomes, mountain contours, rivers
    offscreenNaturalCanvas: document.createElement('canvas'), // Static forest 7-dot & desert stipples
    offscreenUrbanCanvas: document.createElement('canvas'),   // Dynamic built districts & unextracted resource tokens
    outpostPatterns: new Map(),       // "empIdx|borderHex" -> seamless 45-deg diagonal dashed CanvasPattern
    empireGeometry: new Map(),        // empIdx -> { cityLandPath, outpostLandPath, cityBorderPath, outpostBorderPath, rivalBorderPath, hasCity, hasOutpost, clusters, tileCount }
    offscreenScale: 2.0,
    baseDirty: true,
    urbanCanvasDirty: true,
    empireGeomDirty: true,
    lastBakedUrbanSig: '',
    lastBakedTerrSig: '',
    lastMapDynamicSig: '',
    mapDirty: true,
    lastAmbientFrameTs: 0,
    lastViewportKey: '',
    hasAnimatedPins: false,
    lastHudBottom: 0,
    lastHoverKey: '',

    // Historical Timeline & Fast Evolution Scrubber State
    timeline: null,
    timelinePolling: false,
    timelinePollTimer: null,
    replayMode: false,
    replayTurn: 1,
    replayFrameIdx: -1,
    replayFrame: null,
    replayPlaying: false,
    replaySpeed: 8,                   // turns / second (cycles 2 -> 4 -> 8 -> 16)
    replayLastStepTs: 0,
    replayScrubbing: false,
    pendingPlayOnTimelineReady: false,

    cam: {
      x: 40, y: 160, zoom: 1.0,
      tx: 40, ty: 160, tzoom: 1.0,
      vx: 0, vy: 0,
      initialized: false
    },
    drag: { active: false, moved: false, lastX: 0, lastY: 0 },

    pinMode: 'core', // 'core' | 'all' | 'clean'
    hoveredHex: null,
    hoveredPin: null,
    selectedDiploArc: null,
    focusRing: null,
    ripples: [],
    lastSeenToolSeq: 0,
    pinHitboxes: [],
    constructionHitboxes: [],

    dockOpen: true,
    dockWidth: 484,
    activePane: 'paneOverview',
    chartMetric: 'moneyStock',
    chartEmpireScope: 'all',        // 'all' or empireIndex number
    chartHoverIdx: -1,
    chartLockedTurn: -1,
    selectedEmp: 1,
    empOpFilter: 'all',
    diploEmpFilter: 'all',
    selectedDiploPair: '',          // '' or '0-1'
    brainTab: 'strategy',
    brainData: {},

    // Causal & Institutional Analytics Studio State
    analytics: null,
    analyticsPolling: false,
    analyticsPollTimer: null,
    analyticsStaggerTimer: null,
    instSubTab: 'all',              // 'all' | 'religion' | 'civics' | 'wonders'
    chartNodeHitboxes: [],
    diploRowHitboxes: [],
    sigInstitutions: '',
    sigChartRender: '',
    sigDiploGantt: '',

    sigScoreboard: '',
    sigTicker: '',
    sigTelemetry: '',
    sigDynastyVisuals: '',
    sigDynastyOps: '',
    sigDiplomacy: '',
    sigFeedback: '',
    sigBrain: ''
  };

  const mapStage = document.getElementById('worldMapStage');
  const mapCanvas = document.getElementById('worldMapCanvas');
  const mapCtx = mapCanvas.getContext('2d');
  const hoverCard = document.getElementById('mapHoverCard');
  const pinModal = document.getElementById('mapPinModal');
  const topHud = document.querySelector('.top-hud');
  const rightDock = document.getElementById('rightDock');
  const zoomModeToggleBtn = document.getElementById('zoomModeToggleBtn');

  function markMapDirty() {
    state.mapDirty = true;
  }

  function prepareHiDpiCanvas(canvas, cssW, cssH) {
    const dpr = window.devicePixelRatio || 1;
    const tw = Math.max(1, Math.floor(cssW * dpr));
    const th = Math.max(1, Math.floor(cssH * dpr));
    if (canvas.width !== tw || canvas.height !== th) {
      canvas.width = tw;
      canvas.height = th;
    }
    const ctx = canvas.getContext('2d');
    ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
    ctx.clearRect(0, 0, cssW, cssH);
    return ctx;
  }

  function syncDockTopOffset(force = false) {
    if (!topHud || !rightDock) return;
    const rect = topHud.getBoundingClientRect();
    const nextTop = Math.max(96, Math.ceil(rect.bottom + 10));
    if (force || nextTop !== state.lastHudBottom) {
      state.lastHudBottom = nextTop;
      rightDock.style.top = `${nextTop}px`;
    }
  }

  // ==================== HEX GEOMETRY (HUMANKIND: Row+1 = North/UP, Col+1 = East/RIGHT) ====================
  function hexCenterWorld(col, row) {
    const w = SQRT3 * HEX_R;
    const h = 1.5 * HEX_R;
    const xOff = (row & 1) ? w * 0.5 : 0;
    const screenRow = (state.wh - 1) - row;
    return { x: col * w + xOff + w * 0.75, y: screenRow * h + HEX_R * 1.25 };
  }

  function worldToScreen(wx, wy) {
    return { x: wx * state.cam.zoom + state.cam.x, y: wy * state.cam.zoom + state.cam.y };
  }

  function screenToWorld(sx, sy) {
    return { x: (sx - state.cam.x) / state.cam.zoom, y: (sy - state.cam.y) / state.cam.zoom };
  }

  function getNeighborsOddR(col, row, ww, wh) {
    // Exact match to hexVertex edge order [0:E, 1:SE, 2:SW, 3:W, 4:NW, 5:NE] when Row+1 is North (UP) and Row-1 is South (DOWN)
    const odd = (row & 1) === 1;
    const dirs = odd
      ? [[1, 0], [1, -1], [0, -1], [-1, 0], [0, 1], [1, 1]]
      : [[1, 0], [0, -1], [-1, -1], [-1, 0], [-1, 1], [0, 1]];
    return dirs.map(([dc, dr]) => {
      const nr = row + dr;
      if (nr < 0 || nr >= wh) return null;
      return { col: (col + dc + ww) % ww, row: nr };
    });
  }

  function fitInhabitedWorld(instant = false) {
    syncDockTopOffset();
    const hudBottom = topHud ? topHud.getBoundingClientRect().bottom + 12 : 156;
    const rightReserve = (state.dockOpen && window.innerWidth > 960) ? Math.min(state.dockWidth + 16, window.innerWidth * 0.48) : 18;
    const leftReserve = 16;
    const bottomReserve = 56;

    const availW = Math.max(300, window.innerWidth - leftReserve - rightReserve);
    const availH = Math.max(240, window.innerHeight - hudBottom - bottomReserve);

    let minX = 0, maxX = (state.ww + 1.5) * SQRT3 * HEX_R;
    let minY = 0, maxY = (state.wh * 1.5 + 2) * HEX_R;

    if (state.cells && state.cells.some(c => c.explored)) {
      minX = 1e9; maxX = -1e9; minY = 1e9; maxY = -1e9;
      for (const c of state.cells) {
        if (!c.explored && c.owner < 0) continue;
        const p = hexCenterWorld(c.col, c.row);
        if (p.x < minX) minX = p.x;
        if (p.x > maxX) maxX = p.x;
        if (p.y < minY) minY = p.y;
        if (p.y > maxY) maxY = p.y;
      }
      const pad = HEX_R * 3.0;
      minX -= pad; maxX += pad;
      minY -= pad; maxY += pad;
    }

    const bw = Math.max(180, maxX - minX);
    const bh = Math.max(140, maxY - minY);
    const z = Math.max(0.28, Math.min(2.4, Math.min(availW / bw, availH / bh) * 0.96));

    const cx = (minX + maxX) * 0.5;
    const cy = (minY + maxY) * 0.5;
    state.cam.tzoom = z;
    state.cam.tx = leftReserve + availW * 0.5 - cx * z;
    state.cam.ty = hudBottom + availH * 0.5 - cy * z;
    state.cam.vx = 0;
    state.cam.vy = 0;

    if (instant || !state.cam.initialized) {
      state.cam.zoom = state.cam.tzoom;
      state.cam.x = state.cam.tx;
      state.cam.y = state.cam.ty;
      state.cam.initialized = true;
    }
    markMapDirty();
  }

  function flyToHex(col, row, minZoom = 1.75) {
    if (col < 0 || row < 0) return;
    syncDockTopOffset();
    const hudBottom = topHud ? topHud.getBoundingClientRect().bottom + 10 : 150;
    const rightReserve = (state.dockOpen && window.innerWidth > 960) ? Math.min(state.dockWidth + 16, window.innerWidth * 0.48) : 0;
    const cxScreen = (window.innerWidth - rightReserve) * 0.52;
    const cyScreen = hudBottom + (window.innerHeight - hudBottom - 52) * 0.5;

    const z = Math.max(state.cam.tzoom, minZoom);
    const wp = hexCenterWorld(col, row);
    state.cam.tzoom = z;
    state.cam.tx = cxScreen - wp.x * z;
    state.cam.ty = cyScreen - wp.y * z;
    state.cam.vx = 0;
    state.cam.vy = 0;
    state.focusRing = { col, row, born: performance.now(), dur: 2600 };
    markMapDirty();
  }

  // Expose coordinate & historical turn jump helpers for inline clickable chips!
  window.__hkFlyTo = (col, row) => flyToHex(col, row, 1.9);
  window.__hkJumpTurn = (turn) => {
    const t = parseInt(turn, 10);
    if (!Number.isFinite(t) || t <= 0) return;
    state.replayPlaying = false;
    if (state.dockWidth > window.innerWidth * 0.55) applyDockWidth(484, false);
    enterReplayTurn(t);
  };

  // ==================== BUILD FULL PLANET & INDEX DISTRICTS / CONSTRUCTIONS ====================
  function syncSpatialEntityIndices() {
    if (state.replayMode) return;
    state.districtsByHex.clear();
    state.constructionsByHex.clear();
    state.armiesByHex.clear();

    const we = state.dashboard?.worldEntities;
    if (!we) return;

    // Prefer urban district over exploitation if both exist on same hex
    for (const d of (we.districts || [])) {
      const k = `${d.col},${d.row}`;
      const existing = state.districtsByHex.get(k);
      if (!existing || (existing.isExploitation && !d.isExploitation)) {
        state.districtsByHex.set(k, d);
      }
    }

    // Index active and queued map constructions (queueIndex 0 takes priority)
    for (const c of (we.constructions || [])) {
      if (c.targetCol < 0 || c.targetRow < 0) continue;
      const k = `${c.targetCol},${c.targetRow}`;
      const existing = state.constructionsByHex.get(k);
      if (!existing || c.queueIndex < existing.queueIndex) {
        state.constructionsByHex.set(k, c);
      }
    }

    for (const a of (we.armies || [])) {
      if (a.col >= 0 && a.row >= 0) {
        state.armiesByHex.set(`${a.col},${a.row}`, a);
      }
    }

    // Apply live mid-turn territory ownership + City vs Outpost flags from god-view.AllTerritories!
    const liveTerrOwners = we.territoryOwners || null;
    const liveCityFlags = we.territoryCityFlags || null;
    state.activeTerritoryOwners.clear();

    if (liveTerrOwners) {
      for (const [k, v] of Object.entries(liveTerrOwners)) {
        const tid = parseInt(k, 10);
        if (!Number.isNaN(tid) && v >= 0) state.activeTerritoryOwners.set(tid, v);
      }
    } else {
      for (const [tId, t] of state.territories.entries()) {
        if (typeof t.OwnerEmpireIndex === 'number' && t.OwnerEmpireIndex >= 0) {
          state.activeTerritoryOwners.set(tId, t.OwnerEmpireIndex);
        }
      }
    }
    const citySettlementTerrs = new Set();
    for (const s of (we.settlements || [])) {
      if (s.territoryIndex >= 0 && s.empireIndex >= 0) {
        state.activeTerritoryOwners.set(s.territoryIndex, s.empireIndex);
        if (s.status === 'City') citySettlementTerrs.add(s.territoryIndex);
      }
    }

    let ownerOrCityChanged = false;
    if (state.cells) {
      for (const cell of state.cells) {
        if (cell.isWater) continue;
        const tOwner = state.activeTerritoryOwners.has(cell.terr) ? state.activeTerritoryOwners.get(cell.terr) : -1;
        let isCity = false;
        if (tOwner >= 0) {
          if (liveCityFlags && Object.prototype.hasOwnProperty.call(liveCityFlags, String(cell.terr))) {
            isCity = !!liveCityFlags[cell.terr];
          } else if (citySettlementTerrs.has(cell.terr)) {
            isCity = true;
          } else {
            isCity = true; // fallback if legacy snapshot lacks flags
          }
        }
        if (tOwner !== cell.owner || isCity !== !!cell.isCityOwned) {
          cell.owner = tOwner;
          cell.isCityOwned = isCity;
          ownerOrCityChanged = true;
        }
      }
    }

    const dists = we.districts || [];
    let urbanCount = 0;
    let urbanHash = 0;
    for (let i = 0; i < dists.length; i++) {
      const d = dists[i];
      if (!d.isExploitation) {
        urbanCount++;
        urbanHash = (urbanHash * 31 + d.col * 73 + d.row * 17 + (d.empireIndex + 1) * 7) | 0;
      }
    }
    const urbanSig = `${dists.length}|${urbanCount}|${urbanHash}`;
    if (urbanSig !== state.lastBakedUrbanSig) {
      state.lastBakedUrbanSig = urbanSig;
      state.urbanCanvasDirty = true;
      markMapDirty();
    }

    const terrSig = liveTerrOwners
      ? Object.entries(liveTerrOwners).map(([k, v]) => `${k}:${v}:${liveCityFlags?.[k] ? 1 : 0}`).join(',')
      : (we.settlements || []).map(s => `${s.guid}:${s.territoryIndex}:${s.status}`).join(',');
    if (ownerOrCityChanged || terrSig !== state.lastBakedTerrSig) {
      state.lastBakedTerrSig = terrSig;
      state.empireGeomDirty = true;
      markMapDirty();
    }

    const consCount = we.constructions?.length || 0;
    const c0 = consCount > 0 ? we.constructions[0] : null;
    const armySig = (we.armies || []).map(a => `${a.col},${a.row},${a.strength}`).join(';');
    const settSig = (we.settlements || []).map(s => `${s.guid}:${s.population}:${s.currentBuildPct}`).join(';');
    const dynSig = `${consCount}|${c0 ? `${c0.targetCol},${c0.targetRow},${c0.pct}` : ''}|${armySig}|${settSig}|${state.lastSeenToolSeq}`;
    if (dynSig !== state.lastMapDynamicSig) {
      state.lastMapDynamicSig = dynSig;
      markMapDirty();
    }
  }

  function rebuildPlanetGrid() {
    if (!state.worldMap) return;
    const ww = state.worldMap.WorldWidth || state.dashboard?.manifest?.worldWidth || 76;
    const wh = state.worldMap.WorldHeight || state.dashboard?.manifest?.worldHeight || 43;
    state.ww = ww;
    state.wh = wh;

    const terrs = state.worldMap.Territories || [];
    state.territories.clear();
    for (const t of terrs) state.territories.set(t.TerritoryIndex, t);

    const expMap = new Map();
    for (const hc of (state.worldMap.HexCells || [])) {
      const c = hc.Coord ? hc.Coord[0] : (hc.TileIndex % ww);
      const r = hc.Coord ? hc.Coord[1] : Math.floor(hc.TileIndex / ww);
      expMap.set(r * ww + c, hc);
    }

    const terrOwners = new Map();
    for (const t of terrs) {
      if (typeof t.OwnerEmpireIndex === 'number' && t.OwnerEmpireIndex >= 0) {
        terrOwners.set(t.TerritoryIndex, t.OwnerEmpireIndex);
      }
    }
    const liveTerrOwners = state.dashboard?.worldEntities?.territoryOwners;
    const liveCityFlags = state.dashboard?.worldEntities?.territoryCityFlags;
    if (liveTerrOwners) {
      for (const [k, v] of Object.entries(liveTerrOwners)) {
        const tid = parseInt(k, 10);
        if (!Number.isNaN(tid)) {
          if (v >= 0) terrOwners.set(tid, v);
          else terrOwners.delete(tid);
        }
      }
    }
    const citySettlementTerrs = new Set();
    for (const s of (state.dashboard?.worldEntities?.settlements || [])) {
      if (s.territoryIndex >= 0 && s.empireIndex >= 0) {
        terrOwners.set(s.territoryIndex, s.empireIndex);
        if (s.status === 'City') citySettlementTerrs.add(s.territoryIndex);
      }
    }

    const resolveIsCity = (tId, owner) => {
      if (owner < 0) return false;
      if (liveCityFlags && Object.prototype.hasOwnProperty.call(liveCityFlags, String(tId))) {
        return !!liveCityFlags[tId];
      }
      if (citySettlementTerrs.has(tId)) return true;
      return liveCityFlags ? false : true;
    };

    // Detect v0.3.0 ushort.MaxValue (65535 > 0) bug where 100% of land hexes reported HasRiver=true
    const expLandList = (state.worldMap.HexCells || []).filter(h => !h.IsWater);
    const allReportedRiver = expLandList.length > 10 && expLandList.every(h => !!h.HasRiver);

    function inferAuthenticRiver(exp) {
      if (!exp || exp.IsWater) return false;
      if (!allReportedRiver) return !!exp.HasRiver;
      // In HUMANKIND, rivers add +Food above the biome's deterministic base Food yield
      const tl = (exp.Terrain || '').toLowerCase();
      if (tl.includes('mountain')) return false;
      const baseFood = tl.includes('prairie') ? 2 : (tl.includes('drygrass') ? 1 : 0);
      const tileFood = exp.BaseFims?.Food ?? 0;
      return tileFood > baseFood;
    }

    const cells = new Array(ww * wh);
    for (let r = 0; r < wh; r++) {
      for (let c = 0; c < ww; c++) {
        const idx = r * ww + c;
        const exp = expMap.get(idx);
        if (exp) {
          const tId = exp.TerritoryIndex;
          const owner = terrOwners.has(tId) ? terrOwners.get(tId) : -1;
          cells[idx] = {
            col: c, row: r, explored: true,
            terr: tId,
            owner,
            isCityOwned: resolveIsCity(tId, owner),
            isWater: !!exp.IsWater,
            terrain: exp.Terrain || '',
            elev: exp.Elevation ?? 0,
            river: inferAuthenticRiver(exp),
            deposit: exp.Deposit || null,
            baseFims: exp.BaseFims || null
          };
        } else {
          let bestT = null, bestD = 1e9;
          for (const t of terrs) {
            let dx = Math.abs(c - t.VisualCenterColumn);
            if (dx > ww * 0.5) dx = ww - dx;
            const dy = Math.abs(r - t.VisualCenterRow);
            const d2 = dx * dx + dy * dy * 1.12;
            if (d2 < bestD) { bestD = d2; bestT = t; }
          }
          const tId = bestT ? bestT.TerritoryIndex : -1;
          const isOcean = bestT ? !!bestT.IsOcean : true;
          const owner = (!isOcean && terrOwners.has(tId)) ? terrOwners.get(tId) : -1;
          cells[idx] = {
            col: c, row: r, explored: false,
            terr: tId,
            owner,
            isCityOwned: resolveIsCity(tId, owner),
            isWater: isOcean,
            terrain: isOcean ? 'UnexploredSea' : 'UnexploredLand',
            elev: isOcean ? 0 : 2,
            river: false,
            deposit: null,
            baseFims: null
          };
        }
      }
    }

    for (let idx = 0; idx < cells.length; idx++) {
      const cell = cells[idx];
      if (!cell.isWater) continue;
      const nbs = getNeighborsOddR(cell.col, cell.row, ww, wh);
      cell.coastalShelf = nbs.some(nb => nb && !cells[nb.row * ww + nb.col].isWater);
    }

    state.cells = cells;
    state.mapExploredCount = expMap.size;
    if (state.replayMode && state.replayFrame) {
      applyReplayFrameToGrid(state.replayFrame);
    } else {
      state.activeTerritoryOwners = new Map(terrOwners);
    }
    state.baseDirty = true;
    state.urbanCanvasDirty = true;
    state.empireGeomDirty = true;
    markMapDirty();
  }

  // ==================== NYTIMES / MAPBOX MINIMALIST EDITORIAL CARTOGRAPHY ENGINE ====================
  function hexPath(ctx, cx, cy, r) {
    ctx.beginPath();
    for (let i = 0; i < 6; i++) {
      const a = (Math.PI / 180) * (60 * i - 30);
      const x = cx + r * Math.cos(a);
      const y = cy + r * Math.sin(a);
      if (i === 0) ctx.moveTo(x, y); else ctx.lineTo(x, y);
    }
    ctx.closePath();
  }

  function hexVertex(cx, cy, r, idx) {
    const a = (Math.PI / 180) * (60 * ((idx % 6 + 6) % 6) - 30);
    return { x: cx + r * Math.cos(a), y: cy + r * Math.sin(a) };
  }

  function classifyBiomeEditorial(cell) {
    if (cell.isWater) {
      if (!cell.explored) return { kind: 'sea_fog', fill: '#d5e1ea' };
      if (cell.coastalShelf) return { kind: 'sea_shelf', fill: '#e8f2f8' };
      if (cell.shallowMid) return { kind: 'sea_mid', fill: '#e1ecf4' };
      return { kind: 'sea_deep', fill: '#dae6ef' };
    }
    if (!cell.explored) {
      return { kind: 'land_fog', fill: '#eae7e0' };
    }
    const tl = (cell.terrain || '').toLowerCase();
    if (tl.includes('mountain')) {
      return { kind: 'mountain', fill: '#ded9cf' };
    }
    if (tl.includes('forest') || tl.includes('wood')) {
      return { kind: 'forest', fill: '#e3ece0' };
    }
    if (tl.includes('rocky') || tl.includes('stone') || (cell.elev >= 5)) {
      return { kind: 'hill', fill: '#ebe7df' };
    }
    if (tl.includes('desert') || tl.includes('sand') || tl.includes('sterile') || tl.includes('wasteland')) {
      return { kind: 'desert', fill: '#f5efe2' };
    }
    if (tl.includes('arctic') || tl.includes('snow') || tl.includes('ice')) {
      return { kind: 'arctic', fill: '#f3f7f9' };
    }
    if (tl.includes('prairie')) {
      return { kind: 'prairie', fill: '#edf2e6' };
    }
    return { kind: 'savannah', fill: '#f3f1e8' };
  }

  function drawBiomeGeometricMicroTexture(ctx, cx, cy, r, kind) {
    if (kind === 'land_fog') {
      // Subtle 45-degree Mapbox no-data hairline hatch
      ctx.save();
      hexPath(ctx, cx, cy, r - 0.3);
      ctx.clip();
      ctx.strokeStyle = 'rgba(148, 141, 130, 0.15)';
      ctx.lineWidth = 0.55;
      ctx.beginPath();
      for (let d = -r * 1.6; d <= r * 1.6; d += 5.5) {
        ctx.moveTo(cx + d - r, cy - r);
        ctx.lineTo(cx + d + r, cy + r);
      }
      ctx.stroke();
      ctx.restore();
      return;
    }

    if (kind === 'mountain') {
      // Subtle 45-degree architectural stone hatch inside mountain hexes (continuous multi-hex contour isolines are drawn across whole ridges!)
      ctx.save();
      hexPath(ctx, cx, cy, r - 0.5);
      ctx.clip();
      ctx.strokeStyle = 'rgba(100, 92, 80, 0.15)';
      ctx.lineWidth = 0.52;
      ctx.beginPath();
      for (let d = -r * 1.5; d <= r * 1.5; d += 4.0) {
        ctx.moveTo(cx + d - r, cy + r);
        ctx.lineTo(cx + d + r, cy - r);
      }
      ctx.stroke();
      ctx.restore();
      return;
    }

    if (kind === 'forest') {
      // Clean geometric 7-dot hexagonal botanical matrix (ZERO cartoon trees)
      ctx.fillStyle = 'rgba(58, 104, 68, 0.28)';
      const ringR = r * 0.34;
      ctx.beginPath();
      ctx.arc(cx, cy, 0.90, 0, Math.PI * 2);
      for (let i = 0; i < 6; i++) {
        const a = (Math.PI / 3) * i;
        const px = cx + Math.cos(a) * ringR;
        const py = cy + Math.sin(a) * ringR;
        ctx.moveTo(px + 0.86, py);
        ctx.arc(px, py, 0.86, 0, Math.PI * 2);
      }
      ctx.fill();
      return;
    }

    if (kind === 'desert') {
      // Minimalist 5-dot horizontal aeolian stipple
      ctx.fillStyle = 'rgba(176, 146, 98, 0.26)';
      ctx.beginPath();
      for (const [dx, dy] of [[-4.2, -1.8], [0, -1.8], [4.2, -1.8], [-2.1, 2.0], [2.1, 2.0]]) {
        ctx.moveTo(cx + dx + 0.65, cy + dy);
        ctx.arc(cx + dx, cy + dy, 0.65, 0, Math.PI * 2);
      }
      ctx.fill();
    }
  }

  // Continuous Multi-Hex Vector Topographic Contour Isolines (Marching Squares over Mountain & Plateau Massifs)
  function bakeContinuousTopographicContours(ctx, worldW, worldH) {
    const step = 4.5;
    const gw = Math.ceil(worldW / step) + 2;
    const gh = Math.ceil(worldH / step) + 2;
    const field = new Float32Array(gw * gh);

    const sources = [];
    const exploredLandCells = [];
    for (let idx = 0; idx < state.cells.length; idx++) {
      const c = state.cells[idx];
      if (!c.explored || c.isWater) continue;
      exploredLandCells.push(c);
      const tl = (c.terrain || '').toLowerCase();
      const isMtn = tl.includes('mountain');
      const isHill = !isMtn && (tl.includes('rocky') || tl.includes('stone') || c.elev >= 5);
      if (!isMtn && !isHill) continue;

      const p = hexCenterWorld(c.col, c.row);
      const jitterAmp = (((c.col * 7 + c.row * 13) % 5) - 2) * 0.04;
      sources.push({
        x: p.x,
        y: p.y,
        amp: isMtn ? (1.16 + jitterAmp) : (0.44 + jitterAmp * 0.5),
        sigma2: isMtn ? (HEX_R * 0.74) ** 2 : (HEX_R * 0.78) ** 2
      });
    }

    if (sources.length === 0) return;

    const rad = HEX_R * 2.1;
    for (const s of sources) {
      const x0 = Math.max(0, Math.floor((s.x - rad) / step));
      const x1 = Math.min(gw - 1, Math.ceil((s.x + rad) / step));
      const y0 = Math.max(0, Math.floor((s.y - rad) / step));
      const y1 = Math.min(gh - 1, Math.ceil((s.y + rad) / step));
      const inv2Sig = 0.5 / s.sigma2;

      for (let gy = y0; gy <= y1; gy++) {
        const wy = gy * step;
        const dy2 = (wy - s.y) * (wy - s.y);
        const rowOff = gy * gw;
        for (let gx = x0; gx <= x1; gx++) {
          const wx = gx * step;
          const d2 = (wx - s.x) * (wx - s.x) + dy2;
          if (d2 > rad * rad) continue;
          field[rowOff + gx] += s.amp * Math.exp(-d2 * inv2Sig);
        }
      }
    }

    // Clip contour isolines strictly to explored land hexes (static physical base; opaque urban districts paint cleanly above!)
    ctx.save();
    ctx.beginPath();
    for (const c of exploredLandCells) {
      const p = hexCenterWorld(c.col, c.row);
      for (let i = 0; i < 6; i++) {
        const a = (Math.PI / 180) * (60 * i - 30);
        const vx = p.x + (HEX_R - 0.4) * Math.cos(a);
        const vy = p.y + (HEX_R - 0.4) * Math.sin(a);
        if (i === 0) ctx.moveTo(vx, vy); else ctx.lineTo(vx, vy);
      }
      ctx.closePath();
    }
    ctx.clip();

    const levels = [
      { iso: 0.34, stroke: 'rgba(132, 122, 108, 0.25)', lw: 0.60 },
      { iso: 0.58, stroke: 'rgba(104, 95, 82, 0.34)',  lw: 0.72 },
      { iso: 0.86, stroke: 'rgba(92, 83, 70, 0.40)',   lw: 0.78 },
      { iso: 1.14, stroke: 'rgba(82, 74, 62, 0.45)',   lw: 0.82 }
    ];

    const interp = (a, b, va, vb, iso) => {
      const denom = vb - va;
      const t = Math.abs(denom) < 1e-6 ? 0.5 : (iso - va) / denom;
      return a + (b - a) * Math.max(0, Math.min(1, t));
    };

    for (const lv of levels) {
      const iso = lv.iso;
      ctx.strokeStyle = lv.stroke;
      ctx.lineWidth = lv.lw;
      ctx.beginPath();

      for (let gy = 0; gy < gh - 1; gy++) {
        const yTop = gy * step, yBot = (gy + 1) * step;
        const r0 = gy * gw, r1 = (gy + 1) * gw;
        for (let gx = 0; gx < gw - 1; gx++) {
          const v00 = field[r0 + gx];
          const v10 = field[r0 + gx + 1];
          const v11 = field[r1 + gx + 1];
          const v01 = field[r1 + gx];

          const mask = (v00 >= iso ? 1 : 0) | (v10 >= iso ? 2 : 0) | (v11 >= iso ? 4 : 0) | (v01 >= iso ? 8 : 0);
          if (mask === 0 || mask === 15) continue;

          const xLeft = gx * step, xRight = (gx + 1) * step;
          const e0x = interp(xLeft, xRight, v00, v10, iso), e0y = yTop;
          const e1x = xRight, e1y = interp(yTop, yBot, v10, v11, iso);
          const e2x = interp(xLeft, xRight, v01, v11, iso), e2y = yBot;
          const e3x = xLeft,  e3y = interp(yTop, yBot, v00, v01, iso);

          switch (mask) {
            case 1: case 14: ctx.moveTo(e3x, e3y); ctx.lineTo(e0x, e0y); break;
            case 2: case 13: ctx.moveTo(e0x, e0y); ctx.lineTo(e1x, e1y); break;
            case 3: case 12: ctx.moveTo(e3x, e3y); ctx.lineTo(e1x, e1y); break;
            case 4: case 11: ctx.moveTo(e1x, e1y); ctx.lineTo(e2x, e2y); break;
            case 5:
              ctx.moveTo(e3x, e3y); ctx.lineTo(e0x, e0y);
              ctx.moveTo(e1x, e1y); ctx.lineTo(e2x, e2y);
              break;
            case 6: case 9:  ctx.moveTo(e0x, e0y); ctx.lineTo(e2x, e2y); break;
            case 7: case 8:  ctx.moveTo(e3x, e3y); ctx.lineTo(e2x, e2y); break;
            case 10:
              ctx.moveTo(e0x, e0y); ctx.lineTo(e1x, e1y);
              ctx.moveTo(e3x, e3y); ctx.lineTo(e2x, e2y);
              break;
          }
        }
      }
      ctx.stroke();
    }

    ctx.restore();
  }

  function smoothstep(edge0, edge1, x) {
    const t = Math.max(0, Math.min(1, (x - edge0) / (edge1 - edge0)));
    return t * t * (3 - 2 * t);
  }

  function computeContiguousLandClusters(ownedCells, ww, wh) {
    const ownedSet = new Map();
    for (const c of ownedCells) ownedSet.set(c.row * ww + c.col, c);
    const visited = new Set();
    const clusters = [];

    for (const start of ownedCells) {
      const startKey = start.row * ww + start.col;
      if (visited.has(startKey)) continue;
      const queue = [start];
      visited.add(startKey);
      const members = [];

      while (queue.length > 0) {
        const cur = queue.shift();
        members.push(cur);
        // Do NOT wrap horizontally across map seam so split edge continents get independent crisp labels!
        const odd = (cur.row & 1) === 1;
        const dirs = odd
          ? [[1, 0], [1, -1], [0, -1], [-1, 0], [0, 1], [1, 1]]
          : [[1, 0], [0, -1], [-1, -1], [-1, 0], [-1, 1], [0, 1]];
        for (const [dc, dr] of dirs) {
          const nc = cur.col + dc, nr = cur.row + dr;
          if (nc < 0 || nc >= ww || nr < 0 || nr >= wh) continue;
          const nk = nr * ww + nc;
          if (!visited.has(nk) && ownedSet.has(nk)) {
            visited.add(nk);
            queue.push(ownedSet.get(nk));
          }
        }
      }

      let sumX = 0, sumY = 0, minX = 1e9, maxX = -1e9, minY = 1e9, maxY = -1e9;
      for (const m of members) {
        const p = hexCenterWorld(m.col, m.row);
        sumX += p.x; sumY += p.y;
        if (p.x < minX) minX = p.x; if (p.x > maxX) maxX = p.x;
        if (p.y < minY) minY = p.y; if (p.y > maxY) maxY = p.y;
      }
      const avgX = sumX / members.length, avgY = sumY / members.length;
      // Snap label anchor to the member hex closest to centroid so crescent/coastal empires never label over open ocean!
      let bestP = { x: avgX, y: avgY }, bestD = 1e18;
      for (const m of members) {
        const p = hexCenterWorld(m.col, m.row);
        const d2 = (p.x - avgX) ** 2 + (p.y - avgY) ** 2;
        if (d2 < bestD) { bestD = d2; bestP = p; }
      }
      clusters.push({
        cx: bestP.x,
        cy: bestP.y,
        spanW: Math.max(HEX_R * 2, maxX - minX),
        spanH: Math.max(HEX_R * 2, maxY - minY),
        count: members.length
      });
    }

    clusters.sort((a, b) => b.count - a.count);
    return clusters;
  }

  // Seamless 45-Degree Empire-Colored Diagonal Dashed Pattern for Occupied Territories Without a City Yet
  function getOutpostDashPattern(ctx, st) {
    const key = `${st.idx}|${st.border}`;
    let pat = state.outpostPatterns.get(key);
    if (pat) return pat;

    const T = 24;   // world units per periodic tile (line spacing = T / (2*sqrt(2)) ≈ 8.48 world units)
    const S = 2;    // 2x supersampling for razor-sharp diagonals
    const pCvs = document.createElement('canvas');
    pCvs.width = T * S;
    pCvs.height = T * S;
    const pCtx = pCvs.getContext('2d');
    pCtx.scale(S, S);

    pCtx.strokeStyle = st.border;
    pCtx.lineWidth = 2.25;
    pCtx.lineCap = 'round';
    // Period along 45-deg vector (T, -T) is T * sqrt(2) = 33.941 -> 2 exact dash cycles of 16.9705 (dash 9.2 + gap 7.7705)
    const period = T * Math.SQRT2;
    const cycle = period / 2;
    const dashLen = cycle * 0.54;
    const gapLen = cycle - dashLen;

    // Two parallel 45-deg lines per tile (offset by T/2), staggered by half a dash cycle for crisp editorial rhythm
    const drawStaggeredDiag = (cOffset, dashOffset) => {
      pCtx.setLineDash([dashLen, gapLen]);
      pCtx.lineDashOffset = dashOffset;
      pCtx.beginPath();
      for (const k of [-1, 0, 1, 2]) {
        const cVal = cOffset + k * T;
        // Line x + y = cVal: from (x = -T, y = cVal + T) to (x = 2*T, y = cVal - 2*T)
        pCtx.moveTo(-T, cVal + T);
        pCtx.lineTo(2 * T, cVal - 2 * T);
      }
      pCtx.stroke();
    };

    drawStaggeredDiag(0, 0);
    drawStaggeredDiag(T * 0.5, cycle * 0.5);

    pat = ctx.createPattern(pCvs, 'repeat');
    if (pat && typeof DOMMatrix !== 'undefined' && typeof pat.setTransform === 'function') {
      pat.setTransform(new DOMMatrix().scale(1 / S, 1 / S));
    }
    state.outpostPatterns.set(key, pat);
    return pat;
  }

  // TIER 1 + 2: Static Physical Planet & Natural Micro-Textures (Baked ONCE per /api/map load -> 0ms during timeline scrubbing!)
  function bakeStaticPhysicalBase() {
    if (!state.cells) return;
    const ww = state.ww, wh = state.wh;
    const worldW = (ww + 1.8) * SQRT3 * HEX_R;
    const worldH = (wh * 1.5 + 2.5) * HEX_R;
    const scale = state.offscreenScale;

    for (let idx = 0; idx < state.cells.length; idx++) {
      const c = state.cells[idx];
      if (!c.isWater || c.coastalShelf) continue;
      const nbs = getNeighborsOddR(c.col, c.row, ww, wh);
      c.shallowMid = nbs.some(nb => nb && state.cells[nb.row * ww + nb.col].coastalShelf);
    }

    const baseCvs = state.offscreenBaseCanvas;
    baseCvs.width = Math.ceil(worldW * scale);
    baseCvs.height = Math.ceil(worldH * scale);
    const ctx = baseCvs.getContext('2d');
    ctx.save();
    ctx.scale(scale, scale);

    ctx.fillStyle = '#d8e4ed';
    ctx.fillRect(0, 0, worldW, worldH);

    const natCvs = state.offscreenNaturalCanvas;
    natCvs.width = baseCvs.width;
    natCvs.height = baseCvs.height;
    const nCtx = natCvs.getContext('2d');
    nCtx.clearRect(0, 0, natCvs.width, natCvs.height);
    nCtx.save();
    nCtx.scale(scale, scale);

    const coastEdges = [];
    const terrEdges = [];

    for (let idx = 0; idx < state.cells.length; idx++) {
      const cell = state.cells[idx];
      const p = hexCenterWorld(cell.col, cell.row);
      const biome = classifyBiomeEditorial(cell);

      // Base flat biome fill (always visible at all zooms)
      hexPath(ctx, p.x, p.y, HEX_R + 0.22);
      ctx.fillStyle = biome.fill;
      ctx.fill();

      // Mountain & fog hatches belong on base map; forest/desert fine dots belong on natural detail layer
      if (biome.kind === 'mountain' || biome.kind === 'land_fog') {
        drawBiomeGeometricMicroTexture(ctx, p.x, p.y, HEX_R, biome.kind);
      } else if (!cell.deposit) {
        drawBiomeGeometricMicroTexture(nCtx, p.x, p.y, HEX_R, biome.kind);
      }

      // Delicate editorial hex graticule hairline on base
      hexPath(ctx, p.x, p.y, HEX_R);
      if (cell.isWater) {
        ctx.strokeStyle = 'rgba(138, 164, 182, 0.13)';
        ctx.lineWidth = 0.42;
      } else if (!cell.explored) {
        ctx.strokeStyle = 'rgba(145, 138, 126, 0.13)';
        ctx.lineWidth = 0.42;
      } else {
        ctx.strokeStyle = biome.kind === 'mountain'
          ? 'rgba(112, 103, 90, 0.28)'
          : 'rgba(136, 128, 114, 0.16)';
        ctx.lineWidth = 0.48;
      }
      ctx.stroke();

      const nbs = getNeighborsOddR(cell.col, cell.row, ww, wh);
      for (let dir = 0; dir < 6; dir++) {
        const nb = nbs[dir];
        const nbCell = nb ? state.cells[nb.row * ww + nb.col] : null;
        if (!cell.isWater && nbCell && nbCell.isWater) {
          coastEdges.push({ x: p.x, y: p.y, dir, explored: cell.explored || nbCell.explored });
        }
        if (!cell.isWater && nbCell && !nbCell.isWater && cell.terr !== nbCell.terr && cell.terr < nbCell.terr) {
          terrEdges.push({ x: p.x, y: p.y, dir });
        }
      }
    }
    nCtx.restore();

    // Continuous Multi-Hex Topographic Contour Isolines Across Mountain & Plateau Massifs (Base Layer)
    bakeContinuousTopographicContours(ctx, worldW, worldH);

    // Editorial Shoreline Hairline + Subtle Parallel Waterline Contour (Base Layer)
    ctx.save();
    ctx.lineCap = 'round';
    ctx.lineJoin = 'round';
    ctx.strokeStyle = 'rgba(134, 164, 184, 0.34)';
    ctx.lineWidth = 0.65;
    ctx.beginPath();
    for (const ce of coastEdges) {
      if (!ce.explored) continue;
      const v1 = hexVertex(ce.x, ce.y, HEX_R, ce.dir);
      const v2 = hexVertex(ce.x, ce.y, HEX_R, ce.dir + 1);
      const mx = (v1.x + v2.x) * 0.5 - ce.x;
      const my = (v1.y + v2.y) * 0.5 - ce.y;
      const len = Math.hypot(mx, my) || 1;
      const ox = (mx / len) * 2.1;
      const oy = (my / len) * 2.1;
      ctx.moveTo(v1.x * 0.86 + (ce.x + mx) * 0.14 + ox, v1.y * 0.86 + (ce.y + my) * 0.14 + oy);
      ctx.lineTo(v2.x * 0.86 + (ce.x + mx) * 0.14 + ox, v2.y * 0.86 + (ce.y + my) * 0.14 + oy);
    }
    ctx.stroke();

    ctx.strokeStyle = '#90acc0';
    ctx.lineWidth = 1.05;
    ctx.beginPath();
    for (const ce of coastEdges) {
      const v1 = hexVertex(ce.x, ce.y, HEX_R, ce.dir);
      const v2 = hexVertex(ce.x, ce.y, HEX_R, ce.dir + 1);
      ctx.moveTo(v1.x, v1.y);
      ctx.lineTo(v2.x, v2.y);
    }
    ctx.stroke();
    ctx.restore();

    // Internal Territory Administrative Dotted Lines (Base Layer)
    ctx.save();
    ctx.setLineDash([2.0, 2.6]);
    ctx.strokeStyle = 'rgba(92, 86, 76, 0.28)';
    ctx.lineWidth = 0.72;
    ctx.beginPath();
    for (const e of terrEdges) {
      const v1 = hexVertex(e.x, e.y, HEX_R, e.dir);
      const v2 = hexVertex(e.x, e.y, HEX_R, e.dir + 1);
      ctx.moveTo(v1.x, v1.y); ctx.lineTo(v2.x, v2.y);
    }
    ctx.stroke();
    ctx.restore();

    // Hex-Edge Filleted Cartographic Rivers (Base Layer — always visible!)
    bakeHexEdgeFilletedRivers(ctx, ww, wh);
    ctx.restore();

    state.baseDirty = false;
  }

  // TIER 3A: Dynamic Built Districts & Unextracted Resource Tokens (Re-baked ONLY when districts change!)
  function bakeUrbanDistrictCanvas() {
    if (!state.cells) return;
    const scale = state.offscreenScale;

    const urbCvs = state.offscreenUrbanCanvas;
    if (urbCvs.width !== state.offscreenBaseCanvas.width || urbCvs.height !== state.offscreenBaseCanvas.height) {
      urbCvs.width = state.offscreenBaseCanvas.width;
      urbCvs.height = state.offscreenBaseCanvas.height;
    }
    const uCtx = urbCvs.getContext('2d');
    uCtx.clearRect(0, 0, urbCvs.width, urbCvs.height);
    uCtx.save();
    uCtx.scale(scale, scale);

    const activeDistricts = getActiveDistricts();
    for (const d of activeDistricts) {
      const p = hexCenterWorld(d.col, d.row);
      if (d.isExploitation) {
        uCtx.strokeStyle = 'rgba(71, 85, 105, 0.25)';
        uCtx.lineWidth = 0.65;
        for (let i = 0; i < 6; i++) {
          const v = hexVertex(p.x, p.y, HEX_R * 0.84, i);
          const vp = hexVertex(p.x, p.y, HEX_R * 0.84, i + 5);
          const vn = hexVertex(p.x, p.y, HEX_R * 0.84, i + 1);
          uCtx.beginPath();
          uCtx.moveTo(v.x + (vp.x - v.x) * 0.16, v.y + (vp.y - v.y) * 0.16);
          uCtx.lineTo(v.x, v.y);
          uCtx.lineTo(v.x + (vn.x - v.x) * 0.16, v.y + (vn.y - v.y) * 0.16);
          uCtx.stroke();
        }
        continue;
      }

      const cls = classifyDistrict(d);
      if (!cls) continue;
      drawEditorialDistrictHex(uCtx, p.x, p.y, HEX_R, cls);
    }

    for (let idx = 0; idx < state.cells.length; idx++) {
      const cell = state.cells[idx];
      if (!cell.explored || !cell.deposit) continue;
      const d = state.districtsByHex.get(`${cell.col},${cell.row}`);
      if (d && !d.isExploitation) continue;
      const p = hexCenterWorld(cell.col, cell.row);
      drawWildResourceToken(uCtx, p.x, p.y, cell.deposit);
    }
    uCtx.restore();
    state.urbanCanvasDirty = false;
  }

  // TIER 3B: City-vs-Outpost Sovereign Path2D Unions (Re-compiled ONLY when territory ownership/city status changes -> ~1.5ms!)
  function rebuildEmpireGeometry() {
    if (!state.cells) return;
    const ww = state.ww, wh = state.wh;
    const ownedByEmp = new Map();
    const edgesByEmp = new Map();

    for (let idx = 0; idx < state.cells.length; idx++) {
      const cell = state.cells[idx];
      if (cell.owner < 0 || cell.isWater) continue;
      let list = ownedByEmp.get(cell.owner);
      if (!list) { list = []; ownedByEmp.set(cell.owner, list); }
      list.push(cell);

      const p = hexCenterWorld(cell.col, cell.row);
      const nbs = getNeighborsOddR(cell.col, cell.row, ww, wh);
      for (let dir = 0; dir < 6; dir++) {
        const nb = nbs[dir];
        const nbCell = nb ? state.cells[nb.row * ww + nb.col] : null;
        if (!nbCell || nbCell.isWater || nbCell.owner !== cell.owner) {
          const rivalTouch = !!(nbCell && !nbCell.isWater && nbCell.owner >= 0 && nbCell.owner !== cell.owner);
          let eList = edgesByEmp.get(cell.owner);
          if (!eList) { eList = []; edgesByEmp.set(cell.owner, eList); }
          eList.push({ x: p.x, y: p.y, dir, isCity: !!cell.isCityOwned, rivalTouch });
        }
      }
    }

    state.empireGeometry.clear();
    for (const [empIdx, ownedCells] of ownedByEmp.entries()) {
      const cityLandPath = new Path2D();
      const outpostLandPath = new Path2D();
      let hasCity = false, hasOutpost = false;

      for (const c of ownedCells) {
        const targetPath = c.isCityOwned ? cityLandPath : outpostLandPath;
        if (c.isCityOwned) hasCity = true; else hasOutpost = true;
        const p = hexCenterWorld(c.col, c.row);
        for (let i = 0; i < 6; i++) {
          const a = (Math.PI / 180) * (60 * i - 30);
          const vx = p.x + HEX_R * 1.008 * Math.cos(a);
          const vy = p.y + HEX_R * 1.008 * Math.sin(a);
          if (i === 0) targetPath.moveTo(vx, vy); else targetPath.lineTo(vx, vy);
        }
        targetPath.closePath();
      }

      const cityBorderPath = new Path2D();
      const outpostBorderPath = new Path2D();
      const rivalBorderPath = new Path2D();
      for (const e of (edgesByEmp.get(empIdx) || [])) {
        const v1 = hexVertex(e.x, e.y, HEX_R, e.dir);
        const v2 = hexVertex(e.x, e.y, HEX_R, e.dir + 1);
        const bPath = e.isCity ? cityBorderPath : outpostBorderPath;
        bPath.moveTo(v1.x, v1.y);
        bPath.lineTo(v2.x, v2.y);
        if (e.rivalTouch) {
          rivalBorderPath.moveTo(v1.x, v1.y);
          rivalBorderPath.lineTo(v2.x, v2.y);
        }
      }

      const clusters = computeContiguousLandClusters(ownedCells, ww, wh);
      state.empireGeometry.set(empIdx, {
        cityLandPath, outpostLandPath,
        cityBorderPath, outpostBorderPath, rivalBorderPath,
        hasCity, hasOutpost,
        clusters, tileCount: ownedCells.length
      });
    }

    state.empireGeomDirty = false;
  }

  function bakeHexEdgeFilletedRivers(ctx, ww, wh) {
    // Build a deterministic downhill DAG across authentic river cells, then route strictly along shared hex edges!
    const nextInfo = new Map(); // cellIdx -> { type: 'sea'|'cell'|'sink', dir, targetIdx }
    const inDegree = new Map();

    for (let idx = 0; idx < state.cells.length; idx++) {
      const cell = state.cells[idx];
      if (!cell.explored || cell.isWater || !cell.river) continue;
      if (!inDegree.has(idx)) inDegree.set(idx, 0);

      const nbs = getNeighborsOddR(cell.col, cell.row, ww, wh);
      let seaDir = -1;
      let bestDir = -1, bestNbIdx = -1, bestScore = 1e9;

      for (let dir = 0; dir < 6; dir++) {
        const nb = nbs[dir];
        if (!nb) continue;
        const nbIdx = nb.row * ww + nb.col;
        const nbCell = state.cells[nbIdx];
        if (!nbCell) continue;

        if (nbCell.isWater) {
          if (seaDir < 0) seaDir = dir;
        } else if (nbCell.explored && nbCell.river) {
          if ((nbCell.elev < cell.elev) || (nbCell.elev === cell.elev && nbIdx > idx)) {
            const sc = nbCell.elev * 1000 + (nbIdx % 97);
            if (sc < bestScore) {
              bestScore = sc;
              bestDir = dir;
              bestNbIdx = nbIdx;
            }
          }
        }
      }

      if (seaDir >= 0) {
        nextInfo.set(idx, { type: 'sea', dir: seaDir, targetIdx: -1 });
      } else if (bestNbIdx >= 0) {
        nextInfo.set(idx, { type: 'cell', dir: bestDir, targetIdx: bestNbIdx });
        inDegree.set(bestNbIdx, (inDegree.get(bestNbIdx) || 0) + 1);
      } else {
        nextInfo.set(idx, { type: 'sink', dir: (cell.col + cell.row) % 6, targetIdx: -1 });
      }
    }

    if (nextInfo.size === 0) return;

    // Assign exit vertex index (0..5 on each cell's hex perimeter) from mouths upstream so shared vertices match 100%!
    const exitVert = new Map();
    const resolveExitVert = (idx, depth = 0) => {
      if (exitVert.has(idx)) return exitVert.get(idx);
      const info = nextInfo.get(idx);
      if (!info || depth > 64) {
        exitVert.set(idx, 0);
        return 0;
      }
      if (info.type === 'sea' || info.type === 'sink') {
        exitVert.set(idx, info.dir % 6);
        return info.dir % 6;
      }
      const vIdx = info.targetIdx;
      const vExit = resolveExitVert(vIdx, depth + 1);
      const outDir = info.dir;
      const inDirOnV = (outDir + 3) % 6;
      // u's vertex outDir === v's vertex (inDirOnV + 1)%6; u's vertex (outDir+1)%6 === v's vertex inDirOnV
      const candV_for_uOut  = (inDirOnV + 1) % 6;
      const candV_for_uOut1 = inDirOnV;
      const distRing = (a, b) => Math.min((b - a + 6) % 6, (a - b + 6) % 6);
      const chosenU = distRing(candV_for_uOut, vExit) <= distRing(candV_for_uOut1, vExit)
        ? outDir
        : (outDir + 1) % 6;
      exitVert.set(idx, chosenU);
      return chosenU;
    };

    for (const idx of nextInfo.keys()) resolveExitVert(idx, 0);

    // Helper: shortest vertex sequence along a single hex's 6-vertex ring from kStart to kEnd
    const walkHexRing = (cx, cy, kStart, kEnd) => {
      const cw = (kEnd - kStart + 6) % 6;
      const ccw = (kStart - kEnd + 6) % 6;
      const pts = [hexVertex(cx, cy, HEX_R, kStart)];
      if (cw <= ccw) {
        for (let s = 1; s <= cw; s++) pts.push(hexVertex(cx, cy, HEX_R, (kStart + s) % 6));
      } else {
        for (let s = 1; s <= ccw; s++) pts.push(hexVertex(cx, cy, HEX_R, (kStart - s + 6) % 6));
      }
      return pts;
    };

    // Trace polylines from every headwater leaf (`inDegree === 0`) all the way to the sea/mouth!
    const polylines = [];
    for (const [startIdx, deg] of inDegree.entries()) {
      if (deg > 0) continue;
      const chainPts = [];
      const appendPts = (pts) => {
        for (const pt of pts) {
          if (chainPts.length > 0) {
            const last = chainPts[chainPts.length - 1];
            if (Math.hypot(pt.x - last.x, pt.y - last.y) < 0.8) continue;
            if (Math.hypot(pt.x - last.x, pt.y - last.y) > HEX_R * 2.2) return false; // world wrap guard
          }
          chainPts.push(pt);
        }
        return true;
      };

      let curr = startIdx;
      let entryVertOnCurr = (exitVert.get(curr) + 2) % 6; // 2-edge headwater reach along leaf hex border
      let guard = 0;

      while (curr >= 0 && nextInfo.has(curr) && guard++ < 64) {
        const cell = state.cells[curr];
        const p = hexCenterWorld(cell.col, cell.row);
        const kExit = exitVert.get(curr);
        if (!appendPts(walkHexRing(p.x, p.y, entryVertOnCurr, kExit))) break;

        const info = nextInfo.get(curr);
        if (info.type === 'sea') {
          // Finish cleanly at the midpoint of the coastal edge so the river mouth opens into the sea
          const vA = hexVertex(p.x, p.y, HEX_R, info.dir);
          const vB = hexVertex(p.x, p.y, HEX_R, (info.dir + 1) % 6);
          appendPts([{ x: (vA.x + vB.x) * 0.5, y: (vA.y + vB.y) * 0.5 }]);
          break;
        }
        if (info.type !== 'cell') break;

        const outDir = info.dir;
        const inDirOnNext = (outDir + 3) % 6;
        // Translate curr's kExit vertex onto next cell's ring index
        entryVertOnCurr = (kExit === outDir) ? (inDirOnNext + 1) % 6 : inDirOnNext;
        curr = info.targetIdx;
      }

      if (chainPts.length >= 2) polylines.push(chainPts);
    }

    if (polylines.length === 0) return;

    const strokeFilletedPolyline = (pts) => {
      ctx.beginPath();
      ctx.moveTo(pts[0].x, pts[0].y);
      for (let i = 1; i < pts.length - 1; i++) {
        const prev = pts[i - 1], cur = pts[i], next = pts[i + 1];
        const d1 = Math.hypot(cur.x - prev.x, cur.y - prev.y) || 1;
        const d2 = Math.hypot(next.x - cur.x, next.y - cur.y) || 1;
        const cut = Math.min(3.8, d1 * 0.35, d2 * 0.35);
        const pIn  = { x: cur.x - ((cur.x - prev.x) / d1) * cut, y: cur.y - ((cur.y - prev.y) / d1) * cut };
        const pOut = { x: cur.x + ((next.x - cur.x) / d2) * cut, y: cur.y + ((next.y - cur.y) / d2) * cut };
        ctx.lineTo(pIn.x, pIn.y);
        ctx.quadraticCurveTo(cur.x, cur.y, pOut.x, pOut.y);
      }
      ctx.lineTo(pts[pts.length - 1].x, pts[pts.length - 1].y);
      ctx.stroke();
    };

    ctx.save();
    ctx.lineCap = 'round';
    ctx.lineJoin = 'round';

    // Crisp subtle white/paper casing so river cleanly parts adjacent terrain/district borders
    ctx.strokeStyle = 'rgba(246, 248, 250, 0.72)';
    ctx.lineWidth = 3.1;
    for (const pts of polylines) strokeFilletedPolyline(pts);

    // Clean flat Mapbox editorial waterway blue
    ctx.strokeStyle = '#5e9bc2';
    ctx.lineWidth = 1.75;
    for (const pts of polylines) strokeFilletedPolyline(pts);

    ctx.restore();
  }

  // ---- Full-Hex Clean Tint + Subtle Geometric Pattern + Hairline Monoline Symbol ----
  function drawEditorialDistrictHex(ctx, cx, cy, r, cls) {
    ctx.save();

    // 1. Clean white paper outer seam (`r`) so adjacent urban tiles stay distinct & airy
    hexPath(ctx, cx, cy, r - 0.15);
    ctx.fillStyle = '#faf9f5';
    ctx.fill();

    // 2. Full-Hex Functional Color Fill (`r - 0.85`)
    const innerR = r - 0.85;
    hexPath(ctx, cx, cy, innerR);
    ctx.fillStyle = cls.fill;
    ctx.fill();

    // 3. Whisper-soft geometric micro-pattern clipped to the hex
    if (cls.hatch && cls.hatch !== 'none') {
      ctx.save();
      hexPath(ctx, cx, cy, innerR - 0.3);
      ctx.clip();
      ctx.strokeStyle = cls.stroke;
      ctx.fillStyle = cls.stroke;
      ctx.globalAlpha = 0.16;
      ctx.lineWidth = 0.6;

      if (cls.hatch === 'diagL') {
        ctx.beginPath();
        for (let d = -r * 1.5; d <= r * 1.5; d += 4.2) {
          ctx.moveTo(cx + d - r, cy - r);
          ctx.lineTo(cx + d + r, cy + r);
        }
        ctx.stroke();
      } else if (cls.hatch === 'diagR') {
        ctx.beginPath();
        for (let d = -r * 1.5; d <= r * 1.5; d += 4.2) {
          ctx.moveTo(cx + d - r, cy + r);
          ctx.lineTo(cx + d + r, cy - r);
        }
        ctx.stroke();
      } else if (cls.hatch === 'grid') {
        ctx.beginPath();
        for (let d = -r; d <= r; d += 4.8) {
          ctx.moveTo(cx + d, cy - r); ctx.lineTo(cx + d, cy + r);
          ctx.moveTo(cx - r, cy + d); ctx.lineTo(cx + r, cy + d);
        }
        ctx.stroke();
      } else if (cls.hatch === 'dots') {
        ctx.beginPath();
        for (let gx = -8; gx <= 8; gx += 4.2) {
          for (let gy = -8; gy <= 8; gy += 4.2) {
            ctx.moveTo(cx + gx + 0.65, cy + gy);
            ctx.arc(cx + gx, cy + gy, 0.65, 0, Math.PI * 2);
          }
        }
        ctx.fill();
      } else if (cls.hatch === 'ring') {
        ctx.globalAlpha = 0.24;
        hexPath(ctx, cx, cy, innerR * 0.78);
        ctx.stroke();
      }
      ctx.restore();
    }

    // 4. Crisp 1px Inner Functional Chroma Border (NO heavy bevels, NO black outlines)
    hexPath(ctx, cx, cy, innerR);
    ctx.strokeStyle = cls.stroke;
    ctx.lineWidth = 1.05;
    ctx.stroke();

    // 5. Delicate Single-Color Bespoke Hairline Vector Symbol Centered Directly in the Hex
    drawMinimalMonolineDistrictSymbol(ctx, cx, cy, cls.glyph || cls.kind, cls.ink, r * 0.36);

    ctx.restore();
  }

  function drawMinimalMonolineDistrictSymbol(ctx, cx, cy, glyphId, ink, s, strokeWidth = 1.15) {
    ctx.save();
    ctx.translate(cx, cy);
    ctx.strokeStyle = ink;
    ctx.fillStyle = ink;
    ctx.lineWidth = strokeWidth;
    ctx.lineCap = 'round';
    ctx.lineJoin = 'round';

    switch (glyphId) {
      // ==================== CORE URBAN & EMBLEMATIC QUARTERS ====================
      case 'citycenter': {
        ctx.beginPath();
        ctx.arc(0, 0, s * 0.60, 0, Math.PI * 2);
        ctx.moveTo(0, -s * 1.0); ctx.lineTo(0, s * 1.0);
        ctx.moveTo(-s * 1.0, 0); ctx.lineTo(s * 1.0, 0);
        ctx.stroke();
        ctx.beginPath();
        ctx.arc(0, 0, s * 0.19, 0, Math.PI * 2);
        ctx.fill();
        break;
      }

      case 'admin': {
        ctx.beginPath();
        ctx.moveTo(-s * 0.45, s * 0.86);
        ctx.lineTo(-s * 0.45, -s * 0.84);
        ctx.lineTo(s * 0.64, -s * 0.38);
        ctx.lineTo(-s * 0.45, 0.06);
        ctx.stroke();
        break;
      }

      case 'food': {
        ctx.beginPath();
        ctx.moveTo(0, s * 0.90);
        ctx.lineTo(0, -s * 0.84);
        ctx.moveTo(-s * 0.54, s * 0.16); ctx.lineTo(0, s * 0.52); ctx.lineTo(s * 0.54, s * 0.16);
        ctx.moveTo(-s * 0.54, -s * 0.30); ctx.lineTo(0, s * 0.06); ctx.lineTo(s * 0.54, -s * 0.30);
        ctx.stroke();
        break;
      }

      case 'industry': {
        ctx.beginPath();
        ctx.arc(0, 0, s * 0.54, 0, Math.PI * 2);
        for (let i = 0; i < 6; i++) {
          const a = (i * Math.PI) / 3;
          ctx.moveTo(Math.cos(a) * s * 0.54, Math.sin(a) * s * 0.54);
          ctx.lineTo(Math.cos(a) * s * 0.92, Math.sin(a) * s * 0.92);
        }
        ctx.stroke();
        break;
      }

      case 'money': {
        ctx.beginPath();
        ctx.arc(0, 0, s * 0.84, 0, Math.PI * 2);
        ctx.moveTo(0, -s * 0.44);
        ctx.lineTo(s * 0.44, 0);
        ctx.lineTo(0, s * 0.44);
        ctx.lineTo(-s * 0.44, 0);
        ctx.closePath();
        ctx.stroke();
        break;
      }

      case 'science': {
        ctx.lineWidth = strokeWidth * 0.88;
        ctx.beginPath(); ctx.ellipse(0, 0, s * 0.96, s * 0.39, 0.52, 0, Math.PI * 2); ctx.stroke();
        ctx.beginPath(); ctx.ellipse(0, 0, s * 0.96, s * 0.39, -0.52, 0, Math.PI * 2); ctx.stroke();
        ctx.beginPath(); ctx.arc(0, 0, s * 0.18, 0, Math.PI * 2); ctx.fill();
        break;
      }

      case 'emb_observatory': {
        // Babylon Astronomy Observatory: Dome + Telescope Slit + Overhead Star
        ctx.beginPath();
        ctx.moveTo(-s * 0.82, s * 0.68);
        ctx.lineTo(s * 0.82, s * 0.68);
        ctx.arc(0, s * 0.68, s * 0.68, Math.PI, 0, false);
        ctx.moveTo(s * 0.16, s * 0.22);
        ctx.lineTo(s * 0.72, -s * 0.46);
        // 4-ray star at top-left
        ctx.moveTo(-s * 0.42, -s * 0.84); ctx.lineTo(-s * 0.42, -s * 0.36);
        ctx.moveTo(-s * 0.66, -s * 0.60); ctx.lineTo(-s * 0.18, -s * 0.60);
        ctx.stroke();
        break;
      }

      case 'emb_canal': {
        // Harappa Canal Network: Three Crisp Parallel Sinusoidal Water Channels
        for (const yOff of [-0.46, 0, 0.46]) {
          ctx.beginPath();
          ctx.moveTo(-s * 0.82, yOff * s);
          ctx.bezierCurveTo(-s * 0.32, (yOff - 0.32) * s, s * 0.32, (yOff + 0.32) * s, s * 0.82, yOff * s);
          ctx.stroke();
        }
        break;
      }

      case 'emb_pyramid':
      case 'emblematic':
      case 'commons': {
        // Isometric 3D-Edge Great Pyramid
        ctx.beginPath();
        ctx.moveTo(0, -s * 0.84);
        ctx.lineTo(-s * 0.86, s * 0.56);
        ctx.lineTo(s * 0.14, s * 0.76);
        ctx.lineTo(s * 0.86, s * 0.38);
        ctx.closePath();
        ctx.moveTo(0, -s * 0.84);
        ctx.lineTo(s * 0.14, s * 0.76);
        ctx.stroke();
        break;
      }

      case 'wonder': {
        // World Wonder: Classical Radiant Monument Star-Crown
        ctx.beginPath();
        ctx.moveTo(-s * 0.76, s * 0.72); ctx.lineTo(s * 0.76, s * 0.72);
        ctx.moveTo(-s * 0.56, s * 0.44); ctx.lineTo(s * 0.56, s * 0.44);
        ctx.moveTo(0, -s * 0.90);
        ctx.lineTo(s * 0.22, -s * 0.24);
        ctx.lineTo(s * 0.84, -s * 0.24);
        ctx.lineTo(s * 0.34, s * 0.14);
        ctx.lineTo(s * 0.50, s * 0.44);
        ctx.moveTo(0, -s * 0.90);
        ctx.lineTo(-s * 0.22, -s * 0.24);
        ctx.lineTo(-s * 0.84, -s * 0.24);
        ctx.lineTo(-s * 0.34, s * 0.14);
        ctx.lineTo(-s * 0.50, s * 0.44);
        ctx.stroke();
        break;
      }

      case 'harbor': {
        // Nautical Anchor (Harbor / Cothon)
        ctx.beginPath();
        ctx.arc(0, -s * 0.62, s * 0.20, 0, Math.PI * 2);
        ctx.moveTo(0, -s * 0.42); ctx.lineTo(0, s * 0.80);
        ctx.moveTo(-s * 0.46, -s * 0.18); ctx.lineTo(s * 0.46, -s * 0.18);
        ctx.stroke();
        ctx.beginPath();
        ctx.arc(0, s * 0.18, s * 0.64, Math.PI * 0.12, Math.PI * 0.88, false);
        ctx.stroke();
        break;
      }

      case 'hamlet': {
        // Twin Minimalist Gable Roofs (Hamlet)
        ctx.beginPath();
        ctx.moveTo(-s * 0.84, s * 0.14); ctx.lineTo(-s * 0.34, -s * 0.52); ctx.lineTo(s * 0.16, s * 0.14);
        ctx.moveTo(-s * 0.64, s * 0.14); ctx.lineTo(-s * 0.64, s * 0.72); ctx.lineTo(s * 0.74, s * 0.72);
        ctx.moveTo(s * 0.04, s * 0.20);  ctx.lineTo(s * 0.44, -s * 0.30);  ctx.lineTo(s * 0.84, s * 0.20);
        ctx.moveTo(s * 0.68, s * 0.20);  ctx.lineTo(s * 0.68, s * 0.72);
        ctx.stroke();
        break;
      }

      case 'holysite': {
        // Sacred Sanctum Torii Gate (Holy Site)
        ctx.beginPath();
        ctx.moveTo(-s * 0.88, -s * 0.62); ctx.quadraticCurveTo(0, -s * 0.42, s * 0.88, -s * 0.62);
        ctx.moveTo(-s * 0.68, -s * 0.22); ctx.lineTo(s * 0.68, -s * 0.22);
        ctx.moveTo(-s * 0.44, -s * 0.48); ctx.lineTo(-s * 0.44, s * 0.82);
        ctx.moveTo(s * 0.44, -s * 0.48);  ctx.lineTo(s * 0.44, s * 0.82);
        ctx.stroke();
        break;
      }

      case 'emb_dome': {
        // Classical Onion Dome & Spire (Mughal Jama Masjid / Ottoman)
        ctx.beginPath();
        ctx.moveTo(0, -s * 0.90); ctx.lineTo(0, -s * 0.62);
        ctx.moveTo(0, -s * 0.62);
        ctx.bezierCurveTo(s * 0.68, -s * 0.28, s * 0.68, s * 0.26, s * 0.46, s * 0.46);
        ctx.moveTo(0, -s * 0.62);
        ctx.bezierCurveTo(-s * 0.68, -s * 0.28, -s * 0.68, s * 0.26, -s * 0.46, s * 0.46);
        ctx.moveTo(-s * 0.78, s * 0.74); ctx.lineTo(s * 0.78, s * 0.74);
        ctx.moveTo(-s * 0.46, s * 0.46); ctx.lineTo(-s * 0.46, s * 0.74);
        ctx.moveTo(s * 0.46, s * 0.46);  ctx.lineTo(s * 0.46, s * 0.74);
        ctx.stroke();
        break;
      }

      case 'ruin': {
        // Minimalist Broken Stone Arch (Ruins)
        ctx.beginPath();
        ctx.moveTo(-s * 0.66, s * 0.72); ctx.lineTo(s * 0.66, s * 0.72);
        ctx.moveTo(-s * 0.44, s * 0.72); ctx.lineTo(-s * 0.44, -s * 0.48); ctx.lineTo(s * 0.14, -s * 0.48);
        ctx.moveTo(s * 0.44, s * 0.72);  ctx.lineTo(s * 0.44, s * 0.08);
        ctx.stroke();
        break;
      }

      // ==================== 8 BESPOKE STRATEGIC RESOURCE SYMBOLS ====================
      case 'res_horse': {
        // Equestrian Chess-Knight Horse-Head Profile
        ctx.beginPath();
        ctx.moveTo(-s * 0.56, s * 0.82);
        ctx.lineTo(s * 0.34, s * 0.82);
        ctx.moveTo(-s * 0.50, s * 0.82);
        ctx.quadraticCurveTo(-s * 0.62, -s * 0.16, -s * 0.18, -s * 0.62);
        ctx.lineTo(-s * 0.06, -s * 0.94); // pricked ear
        ctx.lineTo(s * 0.12, -s * 0.62);
        ctx.lineTo(s * 0.76, -s * 0.10);  // muzzle bridge
        ctx.quadraticCurveTo(s * 0.80, s * 0.16, s * 0.54, s * 0.22);
        ctx.lineTo(s * 0.14, s * 0.15);   // jawline
        ctx.quadraticCurveTo(s * 0.26, s * 0.48, s * 0.24, s * 0.82);
        ctx.stroke();
        ctx.beginPath();
        ctx.arc(s * 0.08, -s * 0.35, Math.max(0.7, s * 0.10), 0, Math.PI * 2);
        ctx.fill();
        break;
      }

      case 'res_pickaxe': {
        // Curved Double-Pointed Mining Pickaxe
        ctx.beginPath();
        ctx.moveTo(-s * 0.68, s * 0.72);
        ctx.lineTo(s * 0.40, -s * 0.36);
        ctx.moveTo(-s * 0.44, -s * 0.64);
        ctx.quadraticCurveTo(s * 0.30, -s * 0.56, s * 0.66, s * 0.28);
        ctx.stroke();
        break;
      }

      case 'res_anvil': {
        // Forged Blacksmith Anvil Silhouette
        ctx.beginPath();
        ctx.moveTo(-s * 0.88, -s * 0.30); // horn point
        ctx.lineTo(-s * 0.30, -s * 0.52);
        ctx.lineTo(s * 0.76, -s * 0.52);  // top face
        ctx.lineTo(s * 0.76, -s * 0.20);
        ctx.quadraticCurveTo(s * 0.24, -s * 0.04, s * 0.58, s * 0.60);
        ctx.lineTo(-s * 0.54, s * 0.60);
        ctx.quadraticCurveTo(-s * 0.20, -s * 0.04, -s * 0.40, -s * 0.16);
        ctx.closePath();
        ctx.stroke();
        break;
      }

      case 'res_coal': {
        // Clean Monoline Flame & Inner Tongue
        ctx.beginPath();
        ctx.moveTo(0, -s * 0.88);
        ctx.bezierCurveTo(s * 0.68, -s * 0.22, s * 0.70, s * 0.48, 0, s * 0.84);
        ctx.bezierCurveTo(-s * 0.70, s * 0.48, -s * 0.68, -s * 0.22, 0, -s * 0.88);
        ctx.moveTo(0, -s * 0.12);
        ctx.quadraticCurveTo(s * 0.26, s * 0.32, 0, s * 0.64);
        ctx.quadraticCurveTo(-s * 0.26, s * 0.32, 0, -s * 0.12);
        ctx.stroke();
        break;
      }

      case 'res_saltpeter': {
        // 8-Ray Alchemical Gunpowder Starburst
        ctx.beginPath();
        for (let i = 0; i < 8; i++) {
          const a = (i * Math.PI) / 4;
          const rOut = (i & 1) ? s * 0.56 : s * 0.90;
          ctx.moveTo(Math.cos(a) * s * 0.24, Math.sin(a) * s * 0.24);
          ctx.lineTo(Math.cos(a) * rOut, Math.sin(a) * rOut);
        }
        ctx.stroke();
        ctx.beginPath();
        ctx.arc(0, 0, s * 0.22, 0, Math.PI * 2);
        ctx.stroke();
        break;
      }

      case 'res_oil': {
        // Lattice Oil Derrick Tower
        ctx.beginPath();
        ctx.moveTo(-s * 0.56, s * 0.84);
        ctx.lineTo(-s * 0.18, -s * 0.64);
        ctx.lineTo(s * 0.18, -s * 0.64);
        ctx.lineTo(s * 0.56, s * 0.84);
        ctx.moveTo(-s * 0.32, -s * 0.64); ctx.lineTo(s * 0.32, -s * 0.64);
        ctx.moveTo(-s * 0.36, s * 0.08);  ctx.lineTo(s * 0.36, s * 0.08);
        ctx.moveTo(-s * 0.50, s * 0.64);  ctx.lineTo(s * 0.36, s * 0.08);
        ctx.moveTo(s * 0.50, s * 0.64);   ctx.lineTo(-s * 0.36, s * 0.08);
        // Geyser plume at crown
        ctx.moveTo(0, -s * 0.64); ctx.lineTo(-s * 0.22, -s * 0.92);
        ctx.moveTo(0, -s * 0.64); ctx.lineTo(s * 0.22, -s * 0.92);
        ctx.stroke();
        break;
      }

      case 'res_aluminum': {
        // Twin Swept Aerodynamic Wing Chevrons
        ctx.beginPath();
        ctx.moveTo(-s * 0.78, -s * 0.06); ctx.lineTo(0, -s * 0.64); ctx.lineTo(s * 0.78, -s * 0.06);
        ctx.moveTo(-s * 0.78, s * 0.48);  ctx.lineTo(0, -s * 0.10); ctx.lineTo(s * 0.78, s * 0.48);
        ctx.stroke();
        break;
      }

      case 'res_uranium': {
        // Radiation Trefoil & Nucleus
        ctx.beginPath();
        ctx.arc(0, 0, s * 0.20, 0, Math.PI * 2);
        ctx.fill();
        for (const deg of [-90, 30, 150]) {
          const a0 = ((deg - 26) * Math.PI) / 180;
          const a1 = ((deg + 26) * Math.PI) / 180;
          ctx.beginPath();
          ctx.arc(0, 0, s * 0.84, a0, a1);
          ctx.arc(0, 0, s * 0.42, a1, a0, true);
          ctx.closePath();
          ctx.stroke();
        }
        break;
      }

      // ==================== BESPOKE LUXURY RESOURCE SYMBOLS ====================
      case 'res_herb': {
        // Botanical Herb Sprig with Alternating Lanceolate Leaves
        ctx.beginPath();
        ctx.moveTo(-s * 0.32, s * 0.86);
        ctx.quadraticCurveTo(-s * 0.04, 0, s * 0.34, -s * 0.82);
        // Left & right leaf pairs
        ctx.moveTo(-s * 0.12, s * 0.32);
        ctx.quadraticCurveTo(-s * 0.72, s * 0.16, -s * 0.56, -s * 0.26);
        ctx.quadraticCurveTo(-s * 0.14, -s * 0.10, -s * 0.12, s * 0.32);
        ctx.moveTo(s * 0.04, -s * 0.04);
        ctx.quadraticCurveTo(s * 0.68, -s * 0.02, s * 0.68, s * 0.40);
        ctx.quadraticCurveTo(s * 0.22, s * 0.36, s * 0.04, -s * 0.04);
        ctx.stroke();
        break;
      }

      case 'res_coffee': {
        // Tilted Roasted Coffee Bean + S-Crease
        ctx.save();
        ctx.rotate(0.38);
        ctx.beginPath();
        ctx.ellipse(0, 0, s * 0.58, s * 0.84, 0, 0, Math.PI * 2);
        ctx.moveTo(0, -s * 0.80);
        ctx.bezierCurveTo(s * 0.28, -s * 0.28, -s * 0.28, s * 0.28, 0, s * 0.80);
        ctx.stroke();
        ctx.restore();
        break;
      }

      case 'res_tea': {
        // Twin Symmetric Tea Leaves & Central Bud
        ctx.beginPath();
        ctx.moveTo(0, s * 0.84); ctx.lineTo(0, -s * 0.72);
        ctx.moveTo(0, s * 0.34);
        ctx.quadraticCurveTo(-s * 0.78, s * 0.20, -s * 0.66, -s * 0.44);
        ctx.quadraticCurveTo(-s * 0.10, -s * 0.26, 0, s * 0.34);
        ctx.moveTo(0, s * 0.34);
        ctx.quadraticCurveTo(s * 0.78, s * 0.20, s * 0.66, -s * 0.44);
        ctx.quadraticCurveTo(s * 0.10, -s * 0.26, 0, s * 0.34);
        ctx.stroke();
        break;
      }

      case 'res_blossom': {
        // 3-Petal Saffron Crocus Blossom Chalice
        ctx.beginPath();
        ctx.moveTo(0, s * 0.86); ctx.lineTo(0, s * 0.52);
        // Center petal
        ctx.moveTo(0, s * 0.52);
        ctx.quadraticCurveTo(-s * 0.34, -s * 0.22, 0, -s * 0.86);
        ctx.quadraticCurveTo(s * 0.34, -s * 0.22, 0, s * 0.52);
        // Left & right flaring petals
        ctx.moveTo(0, s * 0.52);
        ctx.quadraticCurveTo(-s * 0.78, s * 0.28, -s * 0.74, -s * 0.42);
        ctx.quadraticCurveTo(-s * 0.26, -s * 0.16, 0, s * 0.52);
        ctx.moveTo(0, s * 0.52);
        ctx.quadraticCurveTo(s * 0.78, s * 0.28, s * 0.74, -s * 0.42);
        ctx.quadraticCurveTo(s * 0.26, -s * 0.16, 0, s * 0.52);
        ctx.stroke();
        break;
      }

      case 'res_dye': {
        // Pigment Mortar Bowl & Angled Pestle
        ctx.beginPath();
        ctx.moveTo(-s * 0.76, s * 0.08); ctx.lineTo(s * 0.76, s * 0.08);
        ctx.arc(0, s * 0.08, s * 0.66, 0, Math.PI, false);
        ctx.moveTo(-s * 0.34, s * 0.82); ctx.lineTo(s * 0.34, s * 0.82);
        ctx.moveTo(s * 0.10, s * 0.08);  ctx.lineTo(s * 0.56, -s * 0.78);
        ctx.stroke();
        break;
      }

      case 'res_timber': {
        // Isometric Cylindrical Hardwood Log & End-Grain
        ctx.beginPath();
        ctx.arc(-s * 0.34, s * 0.24, s * 0.42, 0, Math.PI * 2);
        ctx.stroke();
        ctx.beginPath();
        ctx.arc(-s * 0.34, s * 0.24, Math.max(0.7, s * 0.11), 0, Math.PI * 2);
        ctx.fill();
        ctx.beginPath();
        ctx.moveTo(-s * 0.58, -s * 0.10); ctx.lineTo(s * 0.22, -s * 0.62);
        ctx.moveTo(-s * 0.10, s * 0.58);  ctx.lineTo(s * 0.70, s * 0.06);
        ctx.arc(s * 0.46, -s * 0.28, s * 0.42, -Math.PI * 0.68, Math.PI * 0.32, false);
        ctx.stroke();
        break;
      }

      case 'res_marble': {
        // Classical Ionic Column Capital & Fluted Shaft
        ctx.beginPath();
        ctx.moveTo(-s * 0.76, -s * 0.74); ctx.lineTo(s * 0.76, -s * 0.74);
        ctx.arc(-s * 0.54, -s * 0.48, s * 0.20, 0, Math.PI * 2);
        ctx.moveTo(s * 0.74, -s * 0.48);
        ctx.arc(s * 0.54, -s * 0.48, s * 0.20, 0, Math.PI * 2);
        ctx.moveTo(-s * 0.38, -s * 0.32); ctx.lineTo(-s * 0.38, s * 0.78);
        ctx.moveTo(0, -s * 0.32);         ctx.lineTo(0, s * 0.78);
        ctx.moveTo(s * 0.38, -s * 0.32);  ctx.lineTo(s * 0.38, s * 0.78);
        ctx.moveTo(-s * 0.64, s * 0.78);  ctx.lineTo(s * 0.64, s * 0.78);
        ctx.stroke();
        break;
      }

      case 'res_obsidian': {
        // Flaked Volcanic Spearhead
        ctx.beginPath();
        ctx.moveTo(0, -s * 0.90);
        ctx.lineTo(s * 0.56, s * 0.26);
        ctx.lineTo(s * 0.20, s * 0.42);
        ctx.lineTo(s * 0.24, s * 0.82);
        ctx.lineTo(-s * 0.24, s * 0.82);
        ctx.lineTo(-s * 0.20, s * 0.42);
        ctx.lineTo(-s * 0.56, s * 0.26);
        ctx.closePath();
        ctx.moveTo(0, -s * 0.88); ctx.lineTo(0, s * 0.44);
        ctx.stroke();
        break;
      }

      case 'res_silk': {
        // Flowing Woven Silk Sash Ribbon
        ctx.beginPath();
        ctx.moveTo(-s * 0.78, -s * 0.32);
        ctx.bezierCurveTo(-s * 0.24, -s * 0.78, s * 0.24, s * 0.14, s * 0.78, -s * 0.32);
        ctx.lineTo(s * 0.78, s * 0.32);
        ctx.bezierCurveTo(s * 0.24, s * 0.78, -s * 0.24, -s * 0.14, -s * 0.78, s * 0.32);
        ctx.closePath();
        ctx.stroke();
        break;
      }

      case 'res_incense': {
        // Footed Censer Bowl & Twin Rising Smoke Wisps
        ctx.beginPath();
        ctx.moveTo(-s * 0.66, s * 0.26); ctx.lineTo(s * 0.66, s * 0.26);
        ctx.arc(0, s * 0.26, s * 0.56, 0, Math.PI, false);
        ctx.moveTo(-s * 0.32, s * 0.84); ctx.lineTo(s * 0.32, s * 0.84);
        // Rising sinuous smoke wisps
        ctx.moveTo(-s * 0.22, s * 0.04);
        ctx.bezierCurveTo(-s * 0.46, -s * 0.26, s * 0.02, -s * 0.54, -s * 0.20, -s * 0.86);
        ctx.moveTo(s * 0.22, s * 0.04);
        ctx.bezierCurveTo(-s * 0.02, -s * 0.26, s * 0.46, -s * 0.54, s * 0.22, -s * 0.86);
        ctx.stroke();
        break;
      }

      case 'res_porcelain': {
        // Classical Slender-Neck Ceramic Vase
        ctx.beginPath();
        ctx.moveTo(-s * 0.32, -s * 0.82); ctx.lineTo(s * 0.32, -s * 0.82);
        ctx.moveTo(-s * 0.24, -s * 0.82);
        ctx.quadraticCurveTo(-s * 0.16, -s * 0.42, -s * 0.56, s * 0.08);
        ctx.quadraticCurveTo(-s * 0.62, s * 0.58, -s * 0.28, s * 0.82);
        ctx.lineTo(s * 0.28, s * 0.82);
        ctx.quadraticCurveTo(s * 0.62, s * 0.58, s * 0.56, s * 0.08);
        ctx.quadraticCurveTo(s * 0.16, -s * 0.42, s * 0.24, -s * 0.82);
        ctx.stroke();
        break;
      }

      case 'res_pearl': {
        // Scallop Seashell Fan & Center Pearl
        ctx.beginPath();
        ctx.arc(0, s * 0.24, s * 0.76, Math.PI * 1.08, Math.PI * 1.92, false);
        ctx.lineTo(s * 0.36, s * 0.72);
        ctx.lineTo(-s * 0.36, s * 0.72);
        ctx.closePath();
        ctx.stroke();
        ctx.beginPath();
        ctx.arc(0, s * 0.24, s * 0.22, 0, Math.PI * 2);
        ctx.fill();
        break;
      }

      case 'res_ambergris': {
        // Diverging Whale Tail Fluke
        ctx.beginPath();
        ctx.moveTo(0, s * 0.82); ctx.lineTo(0, s * 0.10);
        ctx.quadraticCurveTo(-s * 0.24, -s * 0.54, -s * 0.84, -s * 0.44);
        ctx.quadraticCurveTo(-s * 0.52, s * 0.08, 0, s * 0.10);
        ctx.quadraticCurveTo(s * 0.24, -s * 0.54, s * 0.84, -s * 0.44);
        ctx.quadraticCurveTo(s * 0.52, s * 0.08, 0, s * 0.10);
        ctx.stroke();
        break;
      }

      case 'res_salt': {
        // Isometric Halite Crystal Cube
        ctx.beginPath();
        for (let i = 0; i < 6; i++) {
          const a = (Math.PI / 180) * (60 * i - 90);
          const x = Math.cos(a) * s * 0.80, y = Math.sin(a) * s * 0.80;
          if (i === 0) ctx.moveTo(x, y); else ctx.lineTo(x, y);
        }
        ctx.closePath();
        ctx.moveTo(0, 0); ctx.lineTo(0, s * 0.80);
        ctx.moveTo(0, 0); ctx.lineTo(-s * 0.69, -s * 0.40);
        ctx.moveTo(0, 0); ctx.lineTo(s * 0.69, -s * 0.40);
        ctx.stroke();
        break;
      }

      case 'res_bullion': {
        // Stacked Trapezoid Treasury Bullion Ingots
        const bar = (cxB, yB, wTop, wBot, hB) => {
          ctx.moveTo(cxB - wTop, yB);
          ctx.lineTo(cxB + wTop, yB);
          ctx.lineTo(cxB + wBot, yB + hB);
          ctx.lineTo(cxB - wBot, yB + hB);
          ctx.closePath();
        };
        ctx.beginPath();
        bar(0, -s * 0.52, s * 0.30, s * 0.46, s * 0.52);
        bar(-s * 0.44, s * 0.12, s * 0.26, s * 0.40, s * 0.50);
        bar(s * 0.44, s * 0.12, s * 0.26, s * 0.40, s * 0.50);
        ctx.stroke();
        break;
      }

      case 'res_papyrus': {
        // Rolled Parchment Scroll
        ctx.beginPath();
        ctx.rect(-s * 0.52, -s * 0.56, s * 1.04, s * 1.18);
        ctx.moveTo(-s * 0.68, -s * 0.56); ctx.lineTo(s * 0.68, -s * 0.56);
        ctx.moveTo(-s * 0.68, s * 0.62);  ctx.lineTo(s * 0.68, s * 0.62);
        ctx.moveTo(-s * 0.26, -s * 0.14); ctx.lineTo(s * 0.26, -s * 0.14);
        ctx.moveTo(-s * 0.26, s * 0.20);  ctx.lineTo(s * 0.26, s * 0.20);
        ctx.stroke();
        break;
      }

      case 'res_lead': {
        // Mason's Plumb-Bob Weight
        ctx.beginPath();
        ctx.moveTo(0, -s * 0.88); ctx.lineTo(0, -s * 0.36);
        ctx.moveTo(-s * 0.46, -s * 0.36);
        ctx.lineTo(s * 0.46, -s * 0.36);
        ctx.lineTo(s * 0.54, s * 0.04);
        ctx.lineTo(0, s * 0.86);
        ctx.lineTo(-s * 0.54, s * 0.04);
        ctx.closePath();
        ctx.stroke();
        break;
      }

      case 'res_mercury': {
        // Classical Alchemical Quicksilver Symbol ☿
        ctx.beginPath();
        ctx.arc(0, -s * 0.06, s * 0.35, 0, Math.PI * 2);
        ctx.stroke();
        ctx.beginPath();
        ctx.arc(0, -s * 0.68, s * 0.34, Math.PI * 0.12, Math.PI * 0.88, false);
        ctx.moveTo(0, s * 0.29); ctx.lineTo(0, s * 0.88);
        ctx.moveTo(-s * 0.28, s * 0.58); ctx.lineTo(s * 0.28, s * 0.58);
        ctx.stroke();
        break;
      }

      case 'res_gem':
      case 'extractor': {
        // Brilliant-Cut Faceted Gemstone
        ctx.beginPath();
        ctx.moveTo(-s * 0.46, -s * 0.70);
        ctx.lineTo(s * 0.46, -s * 0.70);
        ctx.lineTo(s * 0.86, -s * 0.16);
        ctx.lineTo(0, s * 0.84);
        ctx.lineTo(-s * 0.86, -s * 0.16);
        ctx.closePath();
        ctx.moveTo(-s * 0.82, -s * 0.16);
        ctx.lineTo(s * 0.82, -s * 0.16);
        ctx.moveTo(-s * 0.44, -s * 0.68);
        ctx.lineTo(0, s * 0.80);
        ctx.lineTo(s * 0.44, -s * 0.68);
        ctx.stroke();
        break;
      }

      default: {
        // Minimalist Hairline Shield
        ctx.beginPath();
        ctx.moveTo(0, -s * 0.82);
        ctx.lineTo(s * 0.70, -s * 0.50);
        ctx.lineTo(s * 0.56, s * 0.24);
        ctx.lineTo(0, s * 0.84);
        ctx.lineTo(-s * 0.56, s * 0.24);
        ctx.lineTo(-s * 0.70, -s * 0.50);
        ctx.closePath();
        ctx.stroke();
        break;
      }
    }

    ctx.restore();
  }

  function drawWildResourceToken(ctx, cx, cy, depositCode) {
    const prof = getResourceProfile(depositCode);
    const isStrat = String(depositCode).toLowerCase().includes('strategic') || /^resource0[1-8]$/i.test(String(depositCode));
    const glyph = prof ? prof.glyph : (isStrat ? 'res_pickaxe' : 'res_gem');
    const borderCol = prof ? prof.stroke : (isStrat ? '#be123c' : '#b45309');
    const inkCol    = prof ? prof.ink    : (isStrat ? '#881337' : '#78350f');
    const bgCol     = prof ? prof.fill   : (isStrat ? '#ffe4e6' : '#fef3c7');

    ctx.save();
    // Crisp light cartographic token disc (`r = 5.9px` in world space) with soft resource tint & hairline border
    ctx.beginPath();
    ctx.arc(cx, cy - 0.6, 5.9, 0, Math.PI * 2);
    ctx.fillStyle = 'rgba(255, 255, 255, 0.90)';
    ctx.fill();
    ctx.beginPath();
    ctx.arc(cx, cy - 0.6, 5.9, 0, Math.PI * 2);
    ctx.fillStyle = bgCol;
    ctx.globalAlpha = 0.55;
    ctx.fill();
    ctx.globalAlpha = 1.0;

    ctx.strokeStyle = borderCol;
    ctx.lineWidth = 0.95;
    ctx.stroke();

    // Draw that exact resource's bespoke monoline vector glyph inside the token!
    drawMinimalMonolineDistrictSymbol(ctx, cx, cy - 0.6, glyph, inkCol, 3.8, 0.95);
    ctx.restore();
  }

  // ==================== VECTOR GLYPH PAINTER FOR ACTION MEDALLIONS ====================
  function drawVectorGlyph(ctx, glyph, cx, cy, r, color = '#ffffff') {
    ctx.save();
    ctx.translate(cx, cy);
    ctx.strokeStyle = color;
    ctx.fillStyle = color;
    ctx.lineWidth = 1.35;
    ctx.lineCap = 'round';
    ctx.lineJoin = 'round';

    switch (glyph) {
      case 'move':
        ctx.beginPath();
        ctx.moveTo(-r * 0.65, r * 0.25); ctx.lineTo(r * 0.55, -r * 0.35);
        ctx.moveTo(r * 0.05, -r * 0.52); ctx.lineTo(r * 0.6, -r * 0.38); ctx.lineTo(r * 0.35, r * 0.16);
        ctx.stroke(); break;
      case 'compass':
        ctx.beginPath();
        ctx.moveTo(0, -r * 0.72); ctx.lineTo(r * 0.42, 0); ctx.lineTo(0, r * 0.72); ctx.lineTo(-r * 0.42, 0);
        ctx.closePath(); ctx.stroke(); break;
      case 'sword':
      case 'shield':
        ctx.beginPath();
        ctx.moveTo(0, -r * 0.7); ctx.lineTo(r * 0.58, -r * 0.42); ctx.lineTo(r * 0.46, r * 0.25);
        ctx.lineTo(0, r * 0.72); ctx.lineTo(-r * 0.46, r * 0.25); ctx.lineTo(-r * 0.58, -r * 0.42);
        ctx.closePath(); ctx.stroke(); break;
      case 'build':
      case 'pick':
        ctx.beginPath();
        ctx.moveTo(-r * 0.5, r * 0.55); ctx.lineTo(r * 0.25, -r * 0.2);
        ctx.moveTo(-r * 0.05, -r * 0.55); ctx.lineTo(r * 0.58, r * 0.08);
        ctx.stroke(); break;
      case 'coin':
        ctx.beginPath(); ctx.arc(0, 0, r * 0.56, 0, Math.PI * 2); ctx.stroke();
        ctx.beginPath(); ctx.moveTo(0, -r * 0.35); ctx.lineTo(0, r * 0.35); ctx.stroke(); break;
      case 'flag':
      case 'camp':
        ctx.beginPath();
        ctx.moveTo(-r * 0.42, r * 0.68); ctx.lineTo(-r * 0.42, -r * 0.65);
        ctx.lineTo(r * 0.58, -r * 0.32); ctx.lineTo(-r * 0.42, 0.04);
        ctx.stroke(); break;
      case 'crown':
        ctx.beginPath();
        ctx.moveTo(-r * 0.6, r * 0.42); ctx.lineTo(-r * 0.6, -r * 0.35); ctx.lineTo(-r * 0.18, 0.05);
        ctx.lineTo(0, -r * 0.52); ctx.lineTo(r * 0.18, 0.05); ctx.lineTo(r * 0.6, -r * 0.35); ctx.lineTo(r * 0.6, r * 0.42);
        ctx.closePath(); ctx.stroke(); break;
      case 'book':
      case 'scroll':
        ctx.beginPath();
        ctx.rect(-r * 0.52, -r * 0.52, r * 1.04, r * 1.04);
        ctx.moveTo(-r * 0.25, -r * 0.16); ctx.lineTo(r * 0.25, -r * 0.16);
        ctx.moveTo(-r * 0.25, r * 0.18);  ctx.lineTo(r * 0.25, r * 0.18);
        ctx.stroke(); break;
      case 'mail':
      case 'diplo':
        ctx.beginPath();
        ctx.rect(-r * 0.62, -r * 0.44, r * 1.24, r * 0.88);
        ctx.moveTo(-r * 0.6, -r * 0.4); ctx.lineTo(0, r * 0.08); ctx.lineTo(r * 0.6, -r * 0.4);
        ctx.stroke(); break;
      case 'quill':
        ctx.beginPath();
        ctx.moveTo(-r * 0.55, r * 0.55);
        ctx.quadraticCurveTo(-r * 0.1, -r * 0.55, r * 0.58, -r * 0.58);
        ctx.quadraticCurveTo(r * 0.45, r * 0.05, -r * 0.2, r * 0.22);
        ctx.stroke(); break;
      case 'check':
        ctx.beginPath();
        ctx.moveTo(-r * 0.55, 0.05); ctx.lineTo(-r * 0.12, r * 0.48); ctx.lineTo(r * 0.58, -r * 0.42);
        ctx.stroke(); break;
      case 'eye':
        ctx.beginPath(); ctx.ellipse(0, 0, r * 0.64, r * 0.38, 0, 0, Math.PI * 2); ctx.stroke();
        ctx.beginPath(); ctx.arc(0, 0, r * 0.18, 0, Math.PI * 2); ctx.fill(); break;
      case 'alert':
        ctx.beginPath(); ctx.moveTo(0, -r * 0.52); ctx.lineTo(0, r * 0.12); ctx.stroke();
        ctx.beginPath(); ctx.arc(0, r * 0.45, 1.3, 0, Math.PI * 2); ctx.fill(); break;
      default:
        ctx.beginPath();
        ctx.moveTo(0, -r * 0.65); ctx.lineTo(r * 0.2, -r * 0.2); ctx.lineTo(r * 0.65, 0); ctx.lineTo(r * 0.2, r * 0.2);
        ctx.lineTo(0, r * 0.65); ctx.lineTo(-r * 0.2, r * 0.2); ctx.lineTo(-r * 0.65, 0); ctx.lineTo(-r * 0.2, -r * 0.2);
        ctx.closePath(); ctx.stroke(); break;
    }
    ctx.restore();
  }

  // ==================== DEMAND-DRIVEN SMART 60FPS MAP RENDERER (0% IDLE GPU BURN!) ====================
  function animationFrame(now) {
    let needsRender = false;

    // Advance fast historical evolution playback smoothly at configured turns/sec
    if (state.replayPlaying && state.timeline?.frames?.length > 0) {
      const intervalMs = 1000 / Math.max(1, state.replaySpeed);
      if (!state.replayLastStepTs) state.replayLastStepTs = now;
      const elapsed = now - state.replayLastStepTs;
      if (elapsed >= intervalMs) {
        const steps = Math.max(1, Math.min(4, Math.floor(elapsed / intervalMs)));
        state.replayLastStepTs = now - (elapsed % intervalMs);
        const frames = state.timeline.frames;
        const nextIdx = Math.min(frames.length - 1, Math.max(0, state.replayFrameIdx) + steps);
        applyReplayFrameByIndex(nextIdx);
        needsRender = true;
        if (nextIdx >= frames.length - 1) {
          state.replayPlaying = false;
          updateScrubberVisuals();
        }
      }
    }

    const hasVelocity = !state.drag.active && (Math.abs(state.cam.vx) > 0.05 || Math.abs(state.cam.vy) > 0.05);
    if (hasVelocity) {
      state.cam.tx += state.cam.vx;
      state.cam.ty += state.cam.vy;
      state.cam.vx *= 0.88;
      state.cam.vy *= 0.88;
      if (Math.abs(state.cam.vx) <= 0.05) state.cam.vx = 0;
      if (Math.abs(state.cam.vy) <= 0.05) state.cam.vy = 0;
    }

    const dxCam = state.cam.tx - state.cam.x;
    const dyCam = state.cam.ty - state.cam.y;
    const dzCam = state.cam.tzoom - state.cam.zoom;
    const camGliding = hasVelocity || Math.abs(dxCam) > 0.12 || Math.abs(dyCam) > 0.12 || Math.abs(dzCam) > 0.0004;
    if (camGliding) {
      state.cam.x += dxCam * 0.24;
      state.cam.y += dyCam * 0.24;
      state.cam.zoom += dzCam * 0.24;
      needsRender = true;
    } else if (dxCam !== 0 || dyCam !== 0 || dzCam !== 0) {
      state.cam.x = state.cam.tx;
      state.cam.y = state.cam.ty;
      state.cam.zoom = state.cam.tzoom;
      needsRender = true;
    }

    const vpKey = `${window.innerWidth}x${window.innerHeight}@${window.devicePixelRatio || 1}`;
    if (vpKey !== state.lastViewportKey) {
      state.lastViewportKey = vpKey;
      needsRender = true;
    }

    const hasActiveAnim = !!state.focusRing || (!state.replayMode && state.ripples.length > 0);
    if (state.mapDirty || state.baseDirty || state.urbanCanvasDirty || state.empireGeomDirty || state.drag.active || hasActiveAnim) {
      needsRender = true;
    } else if (!state.replayMode && (state.selectedDiploArc || state.hasAnimatedPins) && (now - state.lastAmbientFrameTs) >= 120) {
      // Gentle 8-FPS cadence for ambient dashed movement/courier arcs when camera is completely idle
      state.lastAmbientFrameTs = now;
      needsRender = true;
    }

    if (needsRender) {
      state.mapDirty = false;
      renderMapFrame(now);
    }
    requestAnimationFrame(animationFrame);
  }

  function renderMapFrame(now) {
    const dpr = window.devicePixelRatio || 1;
    const W = window.innerWidth;
    const H = window.innerHeight;
    const tw = Math.max(1, Math.floor(W * dpr));
    const th = Math.max(1, Math.floor(H * dpr));
    if (mapCanvas.width !== tw || mapCanvas.height !== th) {
      mapCanvas.width = tw;
      mapCanvas.height = th;
    }

    const ctx = mapCtx;
    ctx.save();
    ctx.setTransform(dpr, 0, 0, dpr, 0, 0);

    // Clean Editorial Mist-Slate Background + Delicate Cartographic Graticule
    ctx.fillStyle = '#d8e4ed';
    ctx.fillRect(0, 0, W, H);

    ctx.strokeStyle = 'rgba(122, 148, 166, 0.14)';
    ctx.lineWidth = 0.75;
    const gStep = 128;
    for (let gx = ((state.cam.x % gStep) + gStep) % gStep; gx < W; gx += gStep) {
      ctx.beginPath(); ctx.moveTo(gx, 0); ctx.lineTo(gx, H); ctx.stroke();
    }
    for (let gy = ((state.cam.y % gStep) + gStep) % gStep; gy < H; gy += gStep) {
      ctx.beginPath(); ctx.moveTo(0, gy); ctx.lineTo(W, gy); ctx.stroke();
    }

    state.hasAnimatedPins = false;

    if (state.cells) {
      if (state.baseDirty) bakeStaticPhysicalBase();
      if (state.urbanCanvasDirty) bakeUrbanDistrictCanvas();
      if (state.empireGeomDirty) rebuildEmpireGeometry();

      const drawW = (state.offscreenBaseCanvas.width / state.offscreenScale) * state.cam.zoom;
      const drawH = (state.offscreenBaseCanvas.height / state.offscreenScale) * state.cam.zoom;
      const rScreen = HEX_R * state.cam.zoom;

      // Semantic Zoom Cross-Fade Curves (HUMANKIND Strategic Political Map <-> Tactical Detailed Cell Map!)
      const detailMix = smoothstep(10.5, 20.5, rScreen); // 0.0 zoomed out -> 1.0 zoomed in
      const macroMix  = 1.0 - detailMix;                 // 1.0 zoomed out -> 0.0 zoomed in

      // Keep the zoom-mode toggle button caption synced automatically with live zoom state
      if (zoomModeToggleBtn) {
        const wantLabel = macroMix > 0.5 ? 'Tile view' : 'Territory view';
        if (zoomModeToggleBtn.textContent !== wantLabel) zoomModeToggleBtn.textContent = wantLabel;
      }

      // 1. Physical Base Layer (Ocean, Coasts, Flat Biomes, Continuous Mountain Contours, Rivers)
      ctx.drawImage(state.offscreenBaseCanvas, state.cam.x, state.cam.y, drawW, drawH);

      // 2. Live 60FPS Zoom-Adaptive Empire Political Territory Shading:
      //    - City-controlled territories: solid empire color fill + inward border ribbon
      //    - Outpost/Unbuilt-City territories: airy pale wash + empire-colored 45° diagonal dashed lines!
      const fillAlpha = 0.17 + 0.43 * macroMix;
      const bandAlpha = 0.28 + 0.18 * macroMix;
      const bandWorldW = 7.2 + 4.8 * macroMix;
      const outpostWashAlpha = 0.05 + 0.085 * macroMix;
      const outpostDashAlpha = 0.64 + 0.34 * macroMix;

      ctx.save();
      ctx.translate(state.cam.x, state.cam.y);
      ctx.scale(state.cam.zoom, state.cam.zoom);

      for (const [empIdx, geom] of state.empireGeometry.entries()) {
        const st = empStyle(empIdx);

        if (geom.hasCity) {
          ctx.fillStyle = `rgba(${st.rgb[0]}, ${st.rgb[1]}, ${st.rgb[2]}, ${fillAlpha.toFixed(3)})`;
          ctx.fill(geom.cityLandPath);

          // Rich inward feathered border ribbon clipped strictly to city-controlled territory
          ctx.save();
          ctx.clip(geom.cityLandPath);
          ctx.lineCap = 'round';
          ctx.lineJoin = 'round';
          ctx.strokeStyle = `rgba(${st.rgb[0]}, ${st.rgb[1]}, ${st.rgb[2]}, ${bandAlpha.toFixed(3)})`;
          ctx.lineWidth = bandWorldW;
          ctx.stroke(geom.cityBorderPath);
          ctx.restore();
        }

        if (geom.hasOutpost) {
          // Whisper-light tint + crisp empire-colored 45-degree diagonal dashed strokes across outpost interior
          ctx.fillStyle = `rgba(${st.rgb[0]}, ${st.rgb[1]}, ${st.rgb[2]}, ${outpostWashAlpha.toFixed(3)})`;
          ctx.fill(geom.outpostLandPath);

          const dashPat = getOutpostDashPattern(ctx, st);
          if (dashPat) {
            ctx.save();
            ctx.globalAlpha = outpostDashAlpha;
            ctx.fillStyle = dashPat;
            ctx.fill(geom.outpostLandPath);
            ctx.restore();
          }
        }
      }
      ctx.restore();

      // 3. Detailed Natural Dots + Built Functional Districts, Wonders, Harbors & Bespoke Resource Icons
      if (detailMix > 0.02) {
        ctx.save();
        ctx.globalAlpha = detailMix;
        ctx.drawImage(state.offscreenNaturalCanvas, state.cam.x, state.cam.y, drawW, drawH);
        ctx.drawImage(state.offscreenUrbanCanvas, state.cam.x, state.cam.y, drawW, drawH);
        ctx.restore();
      }

      // 4. Crisp Screen-Space-Normalized Sovereign Outer Borders (Solid for Cities, Dashed for Outposts!)
      ctx.save();
      ctx.translate(state.cam.x, state.cam.y);
      ctx.scale(state.cam.zoom, state.cam.zoom);
      ctx.lineCap = 'round';
      ctx.lineJoin = 'round';
      const zoomNorm = Math.pow(Math.max(0.45, state.cam.zoom), 0.45);
      const borderWorldW = (2.25 + 1.15 * macroMix) / zoomNorm;

      // Crisp white separation seam where rival countries touch
      ctx.strokeStyle = 'rgba(255, 255, 255, 0.85)';
      ctx.lineWidth = borderWorldW + 1.6 / zoomNorm;
      for (const geom of state.empireGeometry.values()) {
        ctx.stroke(geom.rivalBorderPath);
      }

      for (const [empIdx, geom] of state.empireGeometry.entries()) {
        const st = empStyle(empIdx);
        ctx.strokeStyle = st.border;
        if (geom.hasCity) {
          ctx.setLineDash([]);
          ctx.lineWidth = borderWorldW;
          ctx.stroke(geom.cityBorderPath);
        }
        if (geom.hasOutpost) {
          ctx.setLineDash([5.6 / zoomNorm, 3.8 / zoomNorm]);
          ctx.lineWidth = borderWorldW * 0.92;
          ctx.stroke(geom.outpostBorderPath);
        }
      }
      ctx.setLineDash([]);
      ctx.restore();

      const labelObstacles = [];
      state.constructionHitboxes = [];

      // 5. Macro Geopolitical Country Banners Across Major Landmasses (Visible When Zoomed Out, Smoothly Fades Out on Zoom In!)
      const macroLabelAlpha = smoothstep(0.10, 0.68, macroMix);
      if (macroLabelAlpha > 0.02) {
        ctx.save();
        ctx.textAlign = 'center';
        ctx.textBaseline = 'middle';
        const empList = getActiveEmpires();
        const rankByIdx = new Map(empList.map(e => [e.empireIndex, { rank: rankLabel(e), fame: reading(e.fame) }]));

        for (const [empIdx, geom] of state.empireGeometry.entries()) {
          const st = empStyle(empIdx);
          const metaRank = rankByIdx.get(empIdx);
          for (let ci = 0; ci < geom.clusters.length; ci++) {
            const cl = geom.clusters[ci];
            if (ci > 0 && cl.count < 18) continue; // Primary homeland + major overseas colonies only
            const sp = worldToScreen(cl.cx, cl.cy);
            if (sp.x < -100 || sp.x > W + 100 || sp.y < -60 || sp.y > H + 60) continue;

            const screenSpan = cl.spanW * state.cam.zoom;
            const fontPx = Math.max(11.5, Math.min(24, screenSpan * 0.14 + (ci === 0 ? 3.5 : 1)));
            const labelTxt = st.short.toUpperCase();

            ctx.globalAlpha = macroLabelAlpha * (ci === 0 ? 0.96 : 0.82);
            ctx.font = `800 ${fontPx.toFixed(1)}px "Noto Serif SC", "Inter", Georgia, serif`;
            const lblW = ctx.measureText(labelTxt).width + 10;
            const hasSub = ci === 0 && metaRank && fontPx >= 13;

            ctx.lineJoin = 'round';
            ctx.strokeStyle = 'rgba(255, 255, 255, 0.94)';
            ctx.lineWidth = 4.0;
            ctx.strokeText(labelTxt, sp.x, sp.y - (hasSub ? 6 : 0));
            ctx.fillStyle = st.color;
            ctx.fillText(labelTxt, sp.x, sp.y - (hasSub ? 6 : 0));

            if (hasSub) {
              const subTxt = `#${metaRank.rank} · Fame ${metaRank.fame.toLocaleString('en-US')}`;
              ctx.font = `700 ${Math.max(9.2, fontPx * 0.44).toFixed(1)}px "Inter", "PingFang SC", sans-serif`;
              ctx.lineWidth = 3.0;
              ctx.strokeText(subTxt, sp.x, sp.y + fontPx * 0.56);
              ctx.fillStyle = '#334155';
              ctx.fillText(subTxt, sp.x, sp.y + fontPx * 0.56);
            }

            labelObstacles.push({
              cx: sp.x,
              cy: sp.y,
              w: Math.max(lblW, hasSub ? 96 : 56),
              h: hasSub ? (fontPx * 1.65 + 10) : (fontPx + 8)
            });
          }
        }
        ctx.restore();
      }

      // 6. Zoomed-in Clean Editorial Micro-Typography (Zero dark pill boxes!)
      if (rScreen >= 20) {
        renderZoomedHexOverlays(ctx, W, H, rScreen);
      }

      // 7. LIVE CONSTRUCTION SITES & PLANNED QUEUE BLUEPRINTS (Live Mode Only — Hidden During Historical Evolution Replay!)
      if (!state.replayMode) {
        renderLiveConstructionSitesOnMap(ctx, W, H, rScreen, now, labelObstacles, detailMix);
      }

      // 8. Hovered Hex Crisp Editorial Highlight
      if (state.hoveredHex && !state.hoveredPin) {
        const hp = hexCenterWorld(state.hoveredHex.col, state.hoveredHex.row);
        const sp = worldToScreen(hp.x, hp.y);
        hexPath(ctx, sp.x, sp.y, rScreen - 0.5);
        ctx.strokeStyle = '#0f172a';
        ctx.lineWidth = 1.9;
        ctx.stroke();
      }

      // 9. Unclaimed Territory Editorial Cartographic Watermarks
      if (rScreen >= 13.5) {
        ctx.textAlign = 'center';
        ctx.textBaseline = 'middle';
        ctx.font = `500 ${Math.min(11, Math.max(9, rScreen * 0.48))}px "Inter", "PingFang SC", sans-serif`;
        for (const t of state.territories.values()) {
          if (state.activeTerritoryOwners.has(t.TerritoryIndex)) continue;
          const wp = hexCenterWorld(t.VisualCenterColumn, t.VisualCenterRow);
          const sp = worldToScreen(wp.x, wp.y);
          if (sp.x < -40 || sp.x > W + 40 || sp.y < -20 || sp.y > H + 20) continue;
          ctx.fillStyle = t.IsOcean ? 'rgba(92, 122, 144, 0.50)' : 'rgba(120, 113, 102, 0.54)';
          ctx.fillText(t.Name || `#${t.TerritoryIndex}`, sp.x, sp.y);
        }
      }

      // 10. Settlements (Zoom-Adaptive: Clean Compact City Markers When Zoomed Out, Full Cards + Internal Build Bar When Zoomed In!)
      const compactCityMode = rScreen < 13.5;
      for (const s of getActiveSettlements()) {
        if (s.col < 0 || s.row < 0) continue;
        const wp = hexCenterWorld(s.col, s.row);
        const sp = worldToScreen(wp.x, wp.y);
        if (sp.x < -110 || sp.x > W + 110 || sp.y < -110 || sp.y > H + 110) continue;

        const st = empStyle(s.empireIndex);
        const isCity = s.status === 'City';

        // In macro political view, show crisp minimal dot for outposts and compact capital/city pills to keep nation colors clean
        if (compactCityMode && !isCity) {
          ctx.beginPath();
          ctx.arc(sp.x, sp.y, 2.8, 0, Math.PI * 2);
          ctx.fillStyle = '#ffffff';
          ctx.fill();
          ctx.strokeStyle = st.border;
          ctx.lineWidth = 1.2;
          ctx.stroke();
          continue;
        }

        if (compactCityMode && isCity) {
          // Crisp capital star / city dot + compact pill
          ctx.beginPath();
          ctx.arc(sp.x, sp.y, s.isCapital ? 4.4 : 3.2, 0, Math.PI * 2);
          ctx.fillStyle = '#ffffff';
          ctx.fill();
          ctx.strokeStyle = st.border;
          ctx.lineWidth = 1.6;
          ctx.stroke();

          if ((s.isCapital && rScreen >= 7.5) || rScreen >= 10.5) {
            const cTitle = `${s.isCapital ? '★ ' : ''}${s.name}`;
            ctx.font = `${s.isCapital ? '700 9.8px' : '600 9.0px'} "Inter", "PingFang SC", "Microsoft YaHei", sans-serif`;
            const tw = ctx.measureText(cTitle).width + 10;
            const th = 14.5;
            const bx = sp.x - tw * 0.5;
            const by = sp.y + 6.5;
            const cyBox = by + th * 0.5;
            const collidesBanner = labelObstacles.some(ob => Math.abs(sp.x - ob.cx) < (tw + ob.w) * 0.5 && Math.abs(cyBox - ob.cy) < (th + ob.h) * 0.5);
            if (!collidesBanner) {
              roundRect(ctx, bx, by, tw, th, 3.5);
              ctx.fillStyle = 'rgba(255, 255, 255, 0.92)';
              ctx.fill();
              ctx.strokeStyle = st.border;
              ctx.lineWidth = 1.0;
              ctx.stroke();
              ctx.fillStyle = '#18181b';
              ctx.textAlign = 'center';
              ctx.textBaseline = 'middle';
              ctx.fillText(cTitle, sp.x, by + 7.5);
              labelObstacles.push({ cx: sp.x, cy: cyBox, w: tw + 6, h: th + 6 });
            }
          }
          continue;
        }

        const hasInternalBuild = !state.replayMode && isCity && s.currentBuild && (s.currentBuildCol < 0 || s.currentBuildCol === undefined);
        const title = isCity ? `${s.isCapital ? '★ ' : ''}${s.name} · ${s.population}` : `▲ ${s.name}`;
        ctx.font = `${isCity ? '700 11.2px' : '600 10.2px'} "Inter", "PingFang SC", "Microsoft YaHei", sans-serif`;
        const titleW = ctx.measureText(title).width + (isCity ? 22 : 16);

        let subText = '';
        let subW = 0;
        if (hasInternalBuild) {
          subText = `${s.currentBuild} ${s.currentBuildPct}%`;
          ctx.font = '600 9.5px "Inter", "PingFang SC", "Microsoft YaHei", sans-serif';
          subW = ctx.measureText(subText).width + 16;
        }

        const boxW = Math.max(titleW, subW);
        const boxH = hasInternalBuild ? 32 : (isCity ? 19 : 16.5);
        const bx = sp.x - boxW * 0.5;
        const by = sp.y + Math.max(9, rScreen * 0.64);

        ctx.fillStyle = 'rgba(15, 23, 42, 0.08)';
        roundRect(ctx, bx, by + 1.5, boxW, boxH, 4.5);
        ctx.fill();

        roundRect(ctx, bx, by, boxW, boxH, 4.5);
        ctx.fillStyle = 'rgba(255, 255, 255, 0.96)';
        ctx.fill();
        ctx.lineWidth = isCity ? 1.35 : 1.0;
        ctx.strokeStyle = st.border;
        ctx.stroke();

        if (isCity) {
          ctx.beginPath();
          ctx.arc(bx + 7.5, by + 9.5, 3.3, 0, Math.PI * 2);
          ctx.fillStyle = st.rawHex;
          ctx.fill();
          ctx.strokeStyle = st.border;
          ctx.lineWidth = 0.8;
          ctx.stroke();
        }

        ctx.fillStyle = '#18181b';
        ctx.font = `${isCity ? '700 11.2px' : '600 10.2px'} "Inter", "PingFang SC", "Microsoft YaHei", sans-serif`;
        ctx.textAlign = 'center';
        ctx.textBaseline = 'middle';
        ctx.fillText(title, sp.x + (isCity ? 3.5 : 0), by + 9.6);

        if (hasInternalBuild) {
          roundRect(ctx, bx + 3, by + 18.5, boxW - 6, 10.5, 2.5);
          ctx.fillStyle = '#f1efe9';
          ctx.fill();
          const fillW = Math.max(3, ((boxW - 6) * Math.min(100, s.currentBuildPct)) / 100);
          roundRect(ctx, bx + 3, by + 18.5, fillW, 10.5, 2.5);
          ctx.fillStyle = 'rgba(217, 119, 6, 0.24)';
          ctx.fill();

          ctx.fillStyle = '#92400e';
          ctx.font = '600 9.2px "Inter", "PingFang SC", "Microsoft YaHei", sans-serif';
          ctx.fillText(subText, sp.x, by + 23.8);
        }

        labelObstacles.push({ cx: sp.x, cy: by + boxH * 0.5, w: boxW + 8, h: boxH + 8 });
      }

      // 11. Armies (Clean Tactical Counters)
      for (const a of getActiveArmies()) {
        if (a.col < 0 || a.row < 0) continue;
        const wp = hexCenterWorld(a.col, a.row);
        const sp = worldToScreen(wp.x, wp.y);
        if (sp.x < -60 || sp.x > W + 60 || sp.y < -60 || sp.y > H + 60) continue;

        const st = empStyle(a.empireIndex);
        if (compactCityMode) {
          // Sleek compact military pip in macro view
          ctx.beginPath();
          ctx.arc(sp.x, sp.y, 3.6, 0, Math.PI * 2);
          ctx.fillStyle = st.border;
          ctx.fill();
          ctx.strokeStyle = '#ffffff';
          ctx.lineWidth = 1.0;
          ctx.stroke();
          continue;
        }

        const ax = sp.x + Math.max(8, rScreen * 0.36);
        const ay = sp.y - Math.max(6, rScreen * 0.28);

        roundRect(ctx, ax - 14.5, ay - 7.5, 29, 15, 3.5);
        ctx.fillStyle = 'rgba(255, 255, 255, 0.96)';
        ctx.fill();
        ctx.lineWidth = 1.25;
        ctx.strokeStyle = st.border;
        ctx.stroke();

        ctx.fillStyle = st.rawHex;
        ctx.fillRect(ax - 14, ay - 7, 4.0, 14);

        ctx.fillStyle = '#18181b';
        ctx.font = '700 9.4px "Inter", sans-serif';
        ctx.textAlign = 'center';
        ctx.textBaseline = 'middle';
        ctx.fillText(`${a.strength}`, ax + 2, ay + 0.4);
      }

      if (state.selectedDiploArc && !state.replayMode) {
        const da = state.selectedDiploArc;
        drawCourierArc(ctx, da.x1, da.y1, da.x2, da.y2, da.color, 2.5, 0.9, now);
      }

      if (state.focusRing) {
        const el = now - state.focusRing.born;
        if (el < state.focusRing.dur) {
          const p = (el % 800) / 800;
          const wp = hexCenterWorld(state.focusRing.col, state.focusRing.row);
          const sp = worldToScreen(wp.x, wp.y);
          ctx.beginPath();
          ctx.arc(sp.x, sp.y, rScreen * (0.6 + p * 1.9), 0, Math.PI * 2);
          ctx.strokeStyle = `rgba(217, 119, 6, ${1 - p})`;
          ctx.lineWidth = 2.6;
          ctx.stroke();
        } else state.focusRing = null;
      }

      if (!state.replayMode) {
        state.ripples = state.ripples.filter(rp => (now - rp.born) < rp.dur);
        for (const rp of state.ripples) {
          const p = (now - rp.born) / rp.dur;
          const wp = hexCenterWorld(rp.col, rp.row);
          const sp = worldToScreen(wp.x, wp.y);
          ctx.beginPath();
          ctx.arc(sp.x, sp.y, rScreen * (0.5 + p * 2.4), 0, Math.PI * 2);
          ctx.strokeStyle = rp.ok
            ? `rgba(21, 128, 61, ${(1 - p) * 0.85})`
            : `rgba(185, 28, 28, ${(1 - p) * 0.9})`;
          ctx.lineWidth = 2.2;
          ctx.stroke();
        }
      }

      // 12. On-Map Tool Action Medallions (Live Mode Only)
      state.pinHitboxes = [];
      if (!state.replayMode && state.pinMode !== 'clean' && state.dashboard?.recentToolCalls) {
        renderSpatialToolMedallions(ctx, W, H, rScreen, labelObstacles, now);
      }
    }

    drawMinimalCompass(ctx, W - (state.dockOpen && W > 960 ? 506 : 38), H - 72);
    ctx.restore();
  }

  function renderZoomedHexOverlays(ctx, W, H, rScreen) {
    ctx.textAlign = 'center';
    ctx.textBaseline = 'middle';

    // Show the specific resource inside each district hex.
    if (rScreen >= 23) {
      for (const d of getActiveDistricts()) {
        if (d.isExploitation) continue;
        const wp = hexCenterWorld(d.col, d.row);
        const sp = worldToScreen(wp.x, wp.y);
        if (sp.x < -30 || sp.x > W + 30 || sp.y < -30 || sp.y > H + 30) continue;

        const cls = classifyDistrict(d);
        if (!cls || cls.kind === 'citycenter') continue;

        const shortTag = cls.mapTag || (d.name || cls.short).replace(/\u533a$/, '').slice(0, 3);
        if (!shortTag) continue;
        ctx.font = '600 8.1px "Inter", "PingFang SC", "Microsoft YaHei", sans-serif';
        ctx.fillStyle = cls.ink;
        ctx.globalAlpha = 0.88;
        ctx.fillText(shortTag, sp.x, sp.y + rScreen * 0.54, rScreen * 1.35);
        ctx.globalAlpha = 1.0;
      }
    }

    // Unextracted resource names rendered cleanly underneath each resource's bespoke token
    if (rScreen >= 20 && state.cells) {
      ctx.font = '600 8.3px "Inter", "PingFang SC", "Microsoft YaHei", sans-serif';
      for (const cell of state.cells) {
        if (!cell.explored || !cell.deposit) continue;
        const d = state.districtsByHex.get(`${cell.col},${cell.row}`);
        if (d && !d.isExploitation) continue;
        const wp = hexCenterWorld(cell.col, cell.row);
        const sp = worldToScreen(wp.x, wp.y);
        if (sp.x < -40 || sp.x > W + 40 || sp.y < -30 || sp.y > H + 30) continue;

        const prof = getResourceProfile(cell.deposit);
        const rName = resolveResourceName(cell.deposit);
        const ty = sp.y + Math.max(9.5, rScreen * 0.48);
        ctx.strokeStyle = 'rgba(255, 255, 255, 0.94)';
        ctx.lineWidth = 2.4;
        ctx.strokeText(rName, sp.x, ty, rScreen * 1.5);
        ctx.fillStyle = prof ? prof.ink : '#57534e';
        ctx.fillText(rName, sp.x, ty, rScreen * 1.5);
      }
    }
  }

  function strokeHexPerimeterProgress(ctx, cx, cy, r, pct) {
    const clamped = Math.max(0, Math.min(100, pct)) / 100;
    if (clamped <= 0) return;
    // Start at top vertex (idx = 5 -> angle -90 deg) and advance clockwise around all 6 edges
    const verts = [];
    for (let k = 0; k <= 6; k++) {
      verts.push(hexVertex(cx, cy, r, (5 + k) % 6));
    }
    const totalEdges = 6 * clamped;
    const fullEdges = Math.floor(totalEdges);
    const rem = totalEdges - fullEdges;

    ctx.beginPath();
    ctx.moveTo(verts[0].x, verts[0].y);
    for (let i = 1; i <= fullEdges; i++) {
      ctx.lineTo(verts[i].x, verts[i].y);
    }
    if (fullEdges < 6 && rem > 0) {
      const a = verts[fullEdges], b = verts[fullEdges + 1];
      ctx.lineTo(a.x + (b.x - a.x) * rem, a.y + (b.y - a.y) * rem);
    }
    ctx.stroke();
  }

  function renderLiveConstructionSitesOnMap(ctx, W, H, rScreen, now, labelObstacles, detailMix = 1) {
    const constructions = state.dashboard?.worldEntities?.constructions || [];
    if (constructions.length === 0 || detailMix < 0.08) return;

    const showCallouts = rScreen >= 15.5;
    ctx.save();
    ctx.globalAlpha = smoothstep(0.08, 0.55, detailMix);

    for (const c of constructions) {
      if (c.targetCol < 0 || c.targetRow < 0) continue;
      const isActive = c.queueIndex === 0;
      if (!isActive && rScreen < 17 && state.pinMode !== 'clean') continue;

      const wp = hexCenterWorld(c.targetCol, c.targetRow);
      const sp = worldToScreen(wp.x, wp.y);
      if (sp.x < -90 || sp.x > W + 90 || sp.y < -90 || sp.y > H + 90) continue;

      const innerR = Math.max(5, rScreen - 1.1);

      if (isActive) {
        // 1. Clean Architectural Blueprint Diagonal Hatch Inside the Full Hex (ZERO dark circles!)
        ctx.save();
        hexPath(ctx, sp.x, sp.y, innerR);
        ctx.fillStyle = 'rgba(254, 243, 199, 0.78)';
        ctx.fill();
        ctx.clip();

        ctx.strokeStyle = 'rgba(217, 119, 6, 0.28)';
        ctx.lineWidth = 0.9;
        const step = Math.max(4, rScreen * 0.28);
        ctx.beginPath();
        for (let d = -rScreen * 1.6; d <= rScreen * 1.6; d += step) {
          ctx.moveTo(sp.x + d - rScreen, sp.y + rScreen);
          ctx.lineTo(sp.x + d + rScreen, sp.y - rScreen);
        }
        ctx.stroke();
        ctx.restore();

        // 2. Full Hex Dashed Track + Crisp Clockwise Hex-Perimeter Progress Stroke!
        ctx.save();
        ctx.setLineDash([3, 2.5]);
        hexPath(ctx, sp.x, sp.y, innerR);
        ctx.strokeStyle = 'rgba(180, 83, 9, 0.36)';
        ctx.lineWidth = 1.3;
        ctx.stroke();
        ctx.restore();

        ctx.save();
        ctx.strokeStyle = '#d97706';
        ctx.lineWidth = 2.2;
        ctx.lineCap = 'round';
        ctx.lineJoin = 'round';
        strokeHexPerimeterProgress(ctx, sp.x, sp.y, innerR, Math.max(8, c.pct));
        ctx.restore();

        // Show the specific target district or resource monoline symbol right inside the blueprint hex!
        const bpCls = classifyDistrict({
          definitionName: c.definitionName || '',
          name: c.name || '',
          col: c.targetCol,
          row: c.targetRow,
          isExploitation: false
        });
        const bpGlyph = bpCls?.glyph || 'industry';
        drawMinimalMonolineDistrictSymbol(ctx, sp.x, sp.y, bpGlyph, '#92400e', Math.max(4.5, Math.min(8.2, rScreen * 0.34)), 1.15);

        if (showCallouts) {
          let cleanName = (c.name || 'Project').replace(/\s*\(.*\)$/, '');
          if (bpCls?.kind === 'extractor' && bpCls.mapTag && (cleanName === '\u5de5\u827a\u533a' || cleanName === 'Artisans Quarter')) {
            cleanName = `${bpCls.mapTag} workshop`;
          }
          const tagText = `Building · ${cleanName} ${c.pct}%`;
          ctx.font = '600 9.8px "Inter", "PingFang SC", "Microsoft YaHei", sans-serif';
          const tw = ctx.measureText(tagText).width + 13;
          const th = 17;
          const bx = sp.x - tw * 0.5;
          const by = sp.y - Math.max(21, rScreen * 1.34);

          ctx.strokeStyle = 'rgba(180, 83, 9, 0.55)';
          ctx.lineWidth = 0.95;
          ctx.beginPath();
          ctx.moveTo(sp.x, sp.y - innerR);
          ctx.lineTo(sp.x, by + th);
          ctx.stroke();

          roundRect(ctx, bx, by, tw, th, 4.5);
          ctx.fillStyle = 'rgba(255, 253, 247, 0.96)';
          ctx.fill();
          ctx.lineWidth = 1.05;
          ctx.strokeStyle = '#d97706';
          ctx.stroke();

          ctx.fillStyle = '#78350f';
          ctx.textAlign = 'center';
          ctx.textBaseline = 'middle';
          ctx.fillText(tagText, sp.x, by + 8.8);

          labelObstacles.push({ cx: sp.x, cy: by + th * 0.5, w: tw + 6, h: th + 6 });
        }
      } else {
        // Queued Future District Blueprint: Clean Architectural Dashed Hex + Muted Tabular Index
        ctx.save();
        hexPath(ctx, sp.x, sp.y, innerR * 0.92);
        ctx.fillStyle = 'rgba(254, 243, 199, 0.34)';
        ctx.fill();
        ctx.setLineDash([2.8, 2.6]);
        ctx.strokeStyle = 'rgba(180, 83, 9, 0.52)';
        ctx.lineWidth = 1.05;
        ctx.stroke();
        ctx.restore();

        const bLabel = `#${c.queueIndex + 1}`;
        ctx.font = '700 8.8px "Inter", sans-serif';
        ctx.fillStyle = '#92400e';
        ctx.textAlign = 'center';
        ctx.textBaseline = 'middle';
        ctx.fillText(bLabel, sp.x, sp.y + 0.4);
      }
    }
    ctx.restore();
  }

  function renderSpatialToolMedallions(ctx, W, H, rScreen, labelObstacles, now) {
    const liveTurn = state.dashboard.liveTurn || 1;
    let eligible = state.dashboard.recentToolCalls.filter(tc => {
      if (tc.mapX < 0 || tc.mapY < 0) return false;
      const m = toolMeta(tc.toolName);
      if (state.pinMode === 'core' && !m.core) return false;
      return tc.turn >= liveTurn - 1;
    });

    const curTurnCalls = eligible.filter(tc => tc.turn === liveTurn);
    eligible = (curTurnCalls.length >= 3 ? curTurnCalls : eligible).slice(0, 24);

    const dedup = new Map();
    const list = [];
    const latestSeqPerEmp = new Map();
    for (const tc of eligible) {
      if (!latestSeqPerEmp.has(tc.empireIndex)) latestSeqPerEmp.set(tc.empireIndex, tc.seq);
      const key = `${tc.empireIndex}|${tc.toolName}|${tc.succeeded}|${tc.mapX}|${tc.mapY}`;
      if (dedup.has(key)) {
        dedup.get(key).count++;
      } else {
        const item = { ...tc, count: 1, isLatestForEmpire: latestSeqPerEmp.get(tc.empireIndex) === tc.seq };
        dedup.set(key, item);
        list.push(item);
      }
    }

    for (const tc of list) {
      const st = empStyle(tc.empireIndex);
      if (tc.linkX >= 0 && tc.linkY >= 0 && (tc.linkX !== tc.mapX || tc.linkY !== tc.mapY)) {
        state.hasAnimatedPins = true;
        drawCourierArc(ctx, tc.mapX, tc.mapY, tc.linkX, tc.linkY, st.color, 1.5, 0.55, now);
      } else if (tc.fromX >= 0 && tc.fromY >= 0 && (tc.fromX !== tc.mapX || tc.fromY !== tc.mapY)) {
        state.hasAnimatedPins = true;
        const s1 = worldToScreen(hexCenterWorld(tc.fromX, tc.fromY).x, hexCenterWorld(tc.fromX, tc.fromY).y);
        const s2 = worldToScreen(hexCenterWorld(tc.mapX, tc.mapY).x, hexCenterWorld(tc.mapX, tc.mapY).y);
        ctx.save();
        ctx.setLineDash([4, 4]);
        ctx.lineDashOffset = -((now * 0.02) % 8);
        ctx.strokeStyle = tc.succeeded ? st.color : '#b91c1c';
        ctx.lineWidth = 1.7;
        ctx.beginPath();
        ctx.moveTo(s1.x, s1.y);
        ctx.lineTo(s2.x, s2.y);
        ctx.stroke();
        ctx.restore();
      }
    }

    const byHex = new Map();
    for (const tc of list) {
      const hk = `${tc.mapX},${tc.mapY}`;
      if (!byHex.has(hk)) byHex.set(hk, []);
      byHex.get(hk).push(tc);
    }

    const pins = [];
    const PIN_R = 9.5;

    for (const [, grp] of byHex.entries()) {
      const sub = grp.slice(0, 5);
      for (let i = 0; i < sub.length; i++) {
        const tc = sub[i];
        const wp = hexCenterWorld(tc.mapX, tc.mapY);
        const sp = worldToScreen(wp.x, wp.y);
        if (sp.x < -80 || sp.x > W + 80 || sp.y < -80 || sp.y > H + 80) continue;

        let ox = 0, oy = -Math.max(20, rScreen * 1.28);
        if (sub.length > 1) {
          const arc = Math.PI * 0.92;
          const a0 = -Math.PI * 0.5 - arc * 0.5;
          const a = a0 + (arc * i) / (sub.length - 1);
          const rad = Math.max(25, rScreen * 1.56);
          ox = Math.cos(a) * rad * 1.12;
          oy = Math.sin(a) * rad - 3;
        }

        const m = toolMeta(tc.toolName);
        const showCaption = tc.isLatestForEmpire;
        ctx.font = '600 9.8px "Inter", "PingFang SC", "Microsoft YaHei", sans-serif';
        const capText = `${m.short}${tc.count > 1 ? '×' + tc.count : ''}`;
        const boxW = showCaption ? (ctx.measureText(capText).width + 30) : (PIN_R * 2 + 2);
        const boxH = PIN_R * 2;

        pins.push({ tc, m, capText, showCaption, ax: sp.x, ay: sp.y, x: sp.x + ox, y: sp.y + oy, w: boxW, h: boxH });
      }
    }

    for (let iter = 0; iter < 6; iter++) {
      for (const p of pins) {
        for (const ob of labelObstacles) {
          const minDx = (p.w + ob.w) * 0.5 + 3;
          const minDy = (p.h + ob.h) * 0.5 + 3;
          if (Math.abs(p.x - ob.cx) < minDx && Math.abs(p.y - ob.cy) < minDy) {
            p.y -= (minDy - Math.abs(p.y - ob.cy)) + 2;
          }
        }
      }
      for (let i = 0; i < pins.length; i++) {
        for (let j = i + 1; j < pins.length; j++) {
          const a = pins[i], b = pins[j];
          const minDx = (a.w + b.w) * 0.5 + 4;
          const minDy = (a.h + b.h) * 0.5 + 3;
          const dx = b.x - a.x, dy = b.y - a.y;
          if (Math.abs(dx) < minDx && Math.abs(dy) < minDy) {
            const ox = minDx - Math.abs(dx), oy = minDy - Math.abs(dy);
            if (oy < ox) { const push = oy * 0.52 * (dy >= 0 ? 1 : -1); a.y -= push; b.y += push; }
            else { const push = ox * 0.52 * (dx >= 0 ? 1 : -1); a.x -= push; b.x += push; }
          }
        }
      }
    }

    for (const p of pins) {
      const { tc, m, capText, showCaption, ax, ay, x, y, w, h } = p;
      const st = empStyle(tc.empireIndex);
      const isHovered = state.hoveredPin && state.hoveredPin.tc.seq === tc.seq;
      const statusColor = tc.succeeded ? '#15803d' : '#dc2626';

      ctx.strokeStyle = 'rgba(100, 116, 139, 0.36)';
      ctx.lineWidth = 0.85;
      ctx.beginPath();
      ctx.moveTo(ax, ay - 2);
      ctx.lineTo(x, y);
      ctx.stroke();

      if (showCaption || isHovered) {
        const rx = x - w * 0.5, ry = y - h * 0.5;
        roundRect(ctx, rx, ry, w, h, h * 0.5);
        ctx.fillStyle = 'rgba(255, 255, 255, 0.96)';
        ctx.fill();
        ctx.lineWidth = isHovered ? 1.8 : 1.15;
        ctx.strokeStyle = tc.succeeded ? st.color : statusColor;
        ctx.stroke();

        const cx = rx + PIN_R;
        ctx.beginPath();
        ctx.arc(cx, y, PIN_R - 2.6, 0, Math.PI * 2);
        ctx.fillStyle = st.light;
        ctx.fill();
        drawVectorGlyph(ctx, m.glyph, cx, y, 4.9, st.color);

        ctx.fillStyle = '#18181b';
        ctx.font = '600 9.8px "Inter", "PingFang SC", "Microsoft YaHei", sans-serif';
        ctx.textAlign = 'left';
        ctx.textBaseline = 'middle';
        ctx.fillText(capText, cx + PIN_R - 0.5, y + 0.4);

        ctx.fillStyle = statusColor;
        ctx.font = '800 9.2px sans-serif';
        ctx.textAlign = 'center';
        ctx.fillText(tc.succeeded ? '✓' : '✕', rx + w - 7.5, y + 0.4);

        state.pinHitboxes.push({ x0: rx, y0: ry, x1: rx + w, y1: ry + h, tc });
      } else {
        ctx.beginPath();
        ctx.arc(x, y, PIN_R - 0.5, 0, Math.PI * 2);
        ctx.fillStyle = 'rgba(255, 255, 255, 0.96)';
        ctx.fill();
        ctx.lineWidth = 1.25;
        ctx.strokeStyle = tc.succeeded ? st.color : statusColor;
        ctx.stroke();

        drawVectorGlyph(ctx, m.glyph, x, y, 5.0, st.color);

        const px = x + PIN_R * 0.64, py = y - PIN_R * 0.64;
        ctx.beginPath();
        ctx.arc(px, py, 3.6, 0, Math.PI * 2);
        ctx.fillStyle = statusColor;
        ctx.fill();
        ctx.strokeStyle = '#ffffff';
        ctx.lineWidth = 0.9;
        ctx.stroke();

        state.pinHitboxes.push({ x0: x - PIN_R - 2, y0: y - PIN_R - 2, x1: x + PIN_R + 2, y1: y + PIN_R + 2, tc });
      }
    }
  }

  function drawCourierArc(ctx, c1, r1, c2, r2, color, width, alpha, now) {
    const s1 = worldToScreen(hexCenterWorld(c1, r1).x, hexCenterWorld(c1, r1).y);
    const s2 = worldToScreen(hexCenterWorld(c2, r2).x, hexCenterWorld(c2, r2).y);
    const mx = (s1.x + s2.x) * 0.5;
    const my = (s1.y + s2.y) * 0.5 - Math.hypot(s2.x - s1.x, s2.y - s1.y) * 0.2;
    ctx.save();
    ctx.setLineDash([6, 4]);
    ctx.lineDashOffset = -((now * 0.025) % 10);
    ctx.strokeStyle = color;
    ctx.lineWidth = width;
    ctx.globalAlpha = alpha;
    ctx.beginPath();
    ctx.moveTo(s1.x, s1.y);
    ctx.quadraticCurveTo(mx, my, s2.x, s2.y);
    ctx.stroke();
    ctx.restore();
  }

  function drawMinimalCompass(ctx, cx, cy) {
    ctx.save();
    ctx.translate(cx, cy);
    ctx.strokeStyle = 'rgba(54, 68, 78, 0.36)';
    ctx.fillStyle = 'rgba(54, 68, 78, 0.40)';
    ctx.lineWidth = 1.1;
    ctx.beginPath(); ctx.arc(0, 0, 19, 0, Math.PI * 2); ctx.stroke();
    ctx.beginPath();
    ctx.moveTo(0, -22); ctx.lineTo(4.2, 0); ctx.lineTo(0, -4); ctx.lineTo(-4.2, 0); ctx.closePath();
    ctx.fill();
    ctx.font = '700 9.5px Georgia, serif';
    ctx.textAlign = 'center';
    ctx.fillText('N', 0, -25);
    ctx.restore();
  }

  function roundRect(ctx, x, y, w, h, r) {
    ctx.beginPath();
    ctx.moveTo(x + r, y); ctx.lineTo(x + w - r, y);
    ctx.quadraticCurveTo(x + w, y, x + w, y + r); ctx.lineTo(x + w, y + h - r);
    ctx.quadraticCurveTo(x + w, y + h, x + w - r, y + h); ctx.lineTo(x + r, y + h);
    ctx.quadraticCurveTo(x, y + h, x, y + h - r); ctx.lineTo(x, y + r);
    ctx.quadraticCurveTo(x, y, x + r, y); ctx.closePath();
  }

  // ==================== RICH IN-GAME HEX INSPECTOR HOVER & INTERACTION ====================
  mapStage.addEventListener('mousedown', e => {
    state.drag.active = true;
    state.drag.moved = false;
    state.drag.lastX = e.clientX;
    state.drag.lastY = e.clientY;
    state.cam.vx = 0;
    state.cam.vy = 0;
    mapStage.classList.add('dragging');
    markMapDirty();
  });

  window.addEventListener('mousemove', e => {
    if (state.drag.active) {
      const dx = e.clientX - state.drag.lastX;
      const dy = e.clientY - state.drag.lastY;
      if (Math.hypot(dx, dy) > 2) state.drag.moved = true;
      state.cam.tx += dx; state.cam.ty += dy;
      state.cam.x += dx;  state.cam.y += dy;
      state.cam.vx = dx * 0.65; state.cam.vy = dy * 0.65;
      state.drag.lastX = e.clientX; state.drag.lastY = e.clientY;
      hoverCard.style.display = 'none';
      state.lastHoverKey = '';
      markMapDirty();
      return;
    }
    if (e.target !== mapCanvas) {
      if (state.hoveredPin || state.hoveredHex) {
        hoverCard.style.display = 'none';
        state.hoveredPin = null;
        state.hoveredHex = null;
        state.lastHoverKey = '';
        markMapDirty();
      }
      return;
    }
    handleMapPointerHover(e.clientX, e.clientY);
  });

  window.addEventListener('mouseup', () => {
    if (state.drag.active) {
      state.drag.active = false;
      mapStage.classList.remove('dragging');
      markMapDirty();
    }
  });

  mapStage.addEventListener('wheel', e => {
    e.preventDefault();
    const factor = e.deltaY < 0 ? 1.16 : 0.86;
    const oldZ = state.cam.tzoom;
    const newZ = Math.max(0.26, Math.min(4.2, oldZ * factor));
    const wx = (e.clientX - state.cam.tx) / oldZ;
    const wy = (e.clientY - state.cam.ty) / oldZ;
    state.cam.tzoom = newZ;
    state.cam.tx = e.clientX - wx * newZ;
    state.cam.ty = e.clientY - wy * newZ;
    markMapDirty();
  }, { passive: false });

  mapStage.addEventListener('click', e => {
    if (state.drag.moved) return;
    const pin = hitTestPin(e.clientX, e.clientY);
    if (pin) {
      openPinDetailModal(pin.tc, e.clientX, e.clientY);
    } else {
      pinModal.style.display = 'none';
    }
  });

  function hitTestPin(sx, sy) {
    for (let i = state.pinHitboxes.length - 1; i >= 0; i--) {
      const b = state.pinHitboxes[i];
      if (sx >= b.x0 && sx <= b.x1 && sy >= b.y0 && sy <= b.y1) return b;
    }
    return null;
  }

  function hitTestHex(sx, sy) {
    if (!state.cells) return null;
    const wp = screenToWorld(sx, sy);
    const approxScreenRow = Math.round((wp.y - HEX_R * 1.25) / (1.5 * HEX_R));
    const approxRow = (state.wh - 1) - approxScreenRow;
    if (approxRow < -1 || approxRow > state.wh) return null;

    let best = null, bestD = (HEX_R * 1.04) ** 2;
    for (let r = Math.max(0, approxRow - 1); r <= Math.min(state.wh - 1, approxRow + 1); r++) {
      const w = SQRT3 * HEX_R;
      const xOff = (r & 1) ? w * 0.5 : 0;
      const approxCol = Math.round((wp.x - w * 0.75 - xOff) / w);
      for (let c = Math.max(0, approxCol - 1); c <= Math.min(state.ww - 1, approxCol + 1); c++) {
        const hp = hexCenterWorld(c, r);
        const d2 = (hp.x - wp.x) ** 2 + (hp.y - wp.y) ** 2;
        if (d2 < bestD) { bestD = d2; best = state.cells[r * state.ww + c]; }
      }
    }
    return best;
  }

  function handleMapPointerHover(sx, sy) {
    const pin = hitTestPin(sx, sy);
    if (pin) {
      const pKey = `pin:${pin.tc.seq}`;
      state.hoveredPin = pin;
      state.hoveredHex = null;
      mapCanvas.style.cursor = 'pointer';
      if (pKey === state.lastHoverKey) {
        placeHoverCard(sx, sy);
        return;
      }
      state.lastHoverKey = pKey;
      markMapDirty();
      const tc = pin.tc;
      const st = empStyle(tc.empireIndex);
      const m = toolMeta(tc.toolName);
      const parsed = summarizeToolOperation(tc);
      hoverCard.innerHTML = `
        <div style="display:flex; justify-content:space-between; gap:10px; font-weight:700; margin-bottom:3px;">
          <span style="color:${st.color};">${esc(st.short)} · ${esc(m.label)}</span>
          <span style="color:${tc.succeeded ? '#15803d' : '#dc2626'};">${tc.succeeded ? '✓ Success' : '✕ Rejected'}</span>
        </div>
        <div style="font-size:10.8px; color:#64748b;">Turn T${numText(tc.turn)}·R${numText(tc.round)} · Tile (${numText(tc.mapX)}, ${numText(tc.mapY)}) · Click for details</div>
        <div style="margin-top:4px; font-size:11.3px; color:#1e293b;">${esc(parsed.headline)}</div>
      `;
      placeHoverCard(sx, sy);
      return;
    }

    const hadPin = !!state.hoveredPin;
    state.hoveredPin = null;
    mapCanvas.style.cursor = 'grab';
    const hex = hitTestHex(sx, sy);
    state.hoveredHex = hex;
    if (!hex) {
      if (state.lastHoverKey !== '' || hadPin) {
        state.lastHoverKey = '';
        hoverCard.style.display = 'none';
        markMapDirty();
      }
      return;
    }

    const hKey = `hex:${hex.col},${hex.row}|${state.replayMode ? state.replayTurn : state.lastMapDynamicSig}`;
    if (hKey === state.lastHoverKey) {
      placeHoverCard(sx, sy);
      return;
    }
    state.lastHoverKey = hKey;
    markMapDirty();

    // Build Crisp Editorial Hex Tile Tooltip (NYTimes / Mapbox Light style)
    const hk = `${hex.col},${hex.row}`;
    const dist = state.districtsByHex.get(hk);
    const cons = state.replayMode ? null : state.constructionsByHex.get(hk);
    const army = state.armiesByHex.get(hk);
    const terr = state.territories.get(hex.terr);
    const tName = terr ? `${terr.Name || 'Territory'} (#${hex.terr})` : `Territory #${hex.terr}`;
    const ownerTxt = hex.owner >= 0
      ? (hex.isCityOwned ? `${empStyle(hex.owner).short} city territory` : `${empStyle(hex.owner).short} outpost territory (no city)`)
      : (hex.isWater ? 'Open sea / Water' : 'Unclaimed land');
    const terrainLabel = TERRAIN_LABELS[(hex.terrain || '').toLowerCase()] || hex.terrain;

    let tileRoleHtml = `<span style="color:#475569">${esc(terrainLabel)}</span>`;
    if (dist) {
      const cls = classifyDistrict(dist);
      const settSuffix = dist.settlementName ? ` (${esc(dist.settlementName)})` : '';
      if (dist.isExploitation) {
        tileRoleHtml = `<span style="color:#15803d; font-weight:700;">Exploitation${dist.settlementName ? ` (worked by ${esc(dist.settlementName)})` : ''}</span>`;
      } else {
        tileRoleHtml = `<span style="color:${cls.ink}; font-weight:800;">${esc(dist.name)} · ${esc(cls.catLabel)}${settSuffix}</span>`;
      }
    }

    let consHtml = '';
    if (cons) {
      const label = cons.queueIndex === 0 ? `Building (${numText(cons.pct, '0')}% · Turns left: ${numText(cons.turns)})` : `Queue #${numText((cons.queueIndex ?? 0) + 1)} (est. ${numText(cons.turns)} turns)`;
      consHtml = `<div style="margin-top:5px; padding:3px 7px; border-radius:4px; background:#fffbeb; border:1px solid #fcd34d; color:#92400e; font-weight:700; font-size:11px;">Construction · ${esc(cons.cityName)} ${label} · ${esc(cons.name)} (${numText(cons.invested, '0')}/${numText(cons.cost, '0')} Industry)</div>`;
    }

    let depHtml = '';
    if (hex.deposit) {
      const rName = resolveResourceName(hex.deposit);
      const developed = dist && !dist.isExploitation;
      depHtml = `<div style="margin-top:3px; color:#92400e; font-size:11px; font-weight:700;">◆ Deposit: ${esc(rName)} (${developed ? 'Developed' : 'Undeveloped'})</div>`;
    }

    let armyHtml = '';
    if (army) {
      const guidTag = army.guid ? ` #${army.guid}` : '';
      armyHtml = `<div style="margin-top:3px; color:#1e293b; font-size:11px; font-weight:600;">⚔ ${esc(empStyle(army.empireIndex).short)} army${esc(guidTag)} (${esc(army.unitCount ?? "—")} units · Strength ${esc(army.strength)})</div>`;
    }

    const srcY = dist || hex.baseFims;
    let fimsHtml = '';
    if (hex.explored && srcY) {
      const f = srcY.food ?? srcY.Food ?? 0;
      const i = srcY.industry ?? srcY.Industry ?? 0;
      const m = srcY.money ?? srcY.Money ?? 0;
      const s = srcY.science ?? srcY.Science ?? 0;
      const inf = srcY.influence ?? srcY.Influence ?? 0;
      const pills = [];
      if (f > 0) pills.push(`<span class="mhc-pill" style="background:#dcfce7;color:#166534">Food +${numText(f)}</span>`);
      if (i > 0) pills.push(`<span class="mhc-pill" style="background:#ffedd5;color:#9a3412">Industry +${numText(i)}</span>`);
      if (m > 0) pills.push(`<span class="mhc-pill" style="background:#fef3c7;color:#92400e">Money +${numText(m)}</span>`);
      if (s > 0) pills.push(`<span class="mhc-pill" style="background:#e0f2fe;color:#075985">Science +${numText(s)}</span>`);
      if (inf > 0) pills.push(`<span class="mhc-pill" style="background:#f3e8ff;color:#6b21a8">Influence +${numText(inf)}</span>`);
      if (pills.length > 0) fimsHtml = `<div class="mhc-fims">${pills.join('')}</div>`;
    }

    hoverCard.innerHTML = `
      <div style="display:flex; justify-content:space-between; align-items:baseline; gap:8px;">
        <span style="font-weight:800; color:#0f172a;">Tile (${numText(hex.col)}, ${numText(hex.row)}) · ${esc(tName)}</span>
        <span style="font-size:10.5px; font-weight:600; color:${hex.owner >= 0 ? empStyle(hex.owner).color : '#64748b'};">${esc(ownerTxt)}</span>
      </div>
      <div style="margin-top:2px;">${tileRoleHtml}</div>
      <div style="font-size:10.8px; color:#64748b;">${hex.explored ? `Terrain: ${esc(terrainLabel)} · Elevation ${numText(hex.elev)}${hex.river ? ' · River' : ''}` : 'Unexplored territory (fog of war)'}</div>
      ${fimsHtml}
      ${consHtml}
      ${depHtml}
      ${armyHtml}
    `;
    placeHoverCard(sx, sy);
  }

  function placeHoverCard(sx, sy) {
    hoverCard.style.display = 'block';
    hoverCard.style.left = `${Math.min(window.innerWidth - 340, sx + 14)}px`;
    hoverCard.style.top = `${Math.min(window.innerHeight - 165, sy + 14)}px`;
  }

  function openPinDetailModal(tc, sx, sy) {
    pinModal.innerHTML = `
      <div style="display:flex; justify-content:space-between; align-items:center; margin-bottom:6px;">
        <strong style="font-size:13px;">Tile actions</strong>
        <button class="seg-btn" id="closePinModalBtn">Close ✕</button>
      </div>
      ${renderVisualOperationCardHtml(tc, -1, true)}
    `;
    pinModal.style.display = 'block';
    pinModal.style.left = `${Math.min(window.innerWidth - 375, Math.max(14, sx - 140))}px`;
    pinModal.style.top = `${Math.min(window.innerHeight - 280, Math.max(150, sy + 10))}px`;
    document.getElementById('closePinModalBtn').onclick = () => { pinModal.style.display = 'none'; };
  }

  // ==================== SMART STRUCTURED OPERATION VISUALIZER (ZERO RAW JSON!) ====================
  function parseFiniteIntCoord(v) {
    if (typeof v === 'number') return Number.isSafeInteger(v) && v >= 0 ? v : null;
    if (typeof v === 'string' && /^\d{1,5}$/.test(v.trim())) {
      const n = Number(v.trim());
      return Number.isSafeInteger(n) ? n : null;
    }
    return null;
  }

  function summarizeToolOperation(tc) {
    let args = null;
    try {
      if (tc.argumentsJson && tc.argumentsJson.trim().startsWith('{')) {
        args = JSON.parse(tc.argumentsJson);
      }
    } catch {}

    const chips = [];
    let headline = '';
    const diff = (tc.stateDiffSummary || '').trim();

    if (args) {
      switch (tc.toolName) {
        case 'end_turn': {
          chips.push({ text: 'End turn', cls: 'accent' });
          headline = args.summary || cleanEngineDiff(diff);
          break;
        }
        case 'save_notes': {
          const updated = [];
          if (args.strategy) updated.push('Strategy');
          if (args.cityPlan) updated.push('City plan');
          if (args.techAndSociety) updated.push('Technology and civics');
          if (args.diplomacy) updated.push('Diplomacy and military');
          if (args.pinMilestone) updated.push('Pinned milestone');
          updated.forEach(u => chips.push({ text: `✓ ${u}`, cls: 'accent' }));
          headline = args.note || args.pinMilestone || 'Update strategy notes';
          break;
        }
        case 'city_queue': {
          const opMap = { add: 'Append', replace: 'Replace queue', top: 'Move to front', move: 'Reorder', remove: 'Remove', clear: 'Clear queue' };
          chips.push({ text: opMap[args.op] || `Queue:${args.op || 'Build'}`, cls: 'accent' });
          if (Array.isArray(args.items)) {
            for (const it of args.items.slice(0, 4)) {
              const nm = resolveConstructibleName(it.item);
              const ix = parseFiniteIntCoord(it.x);
              const iy = parseFiniteIntCoord(it.y);
              const hasCoord = ix !== null && iy !== null;
              const xy = hasCoord ? ` @(${ix},${iy})` : '';
              chips.push(hasCoord
                ? { text: `${nm}${xy}`, cls: 'coord', x: ix, y: iy }
                : { text: `${nm}`, cls: '' });
            }
          } else if (args.from !== undefined && args.to !== undefined) {
            chips.push({ text: `Move #${args.from} ➔ #${args.to}` });
          } else if (args.index !== undefined) {
            chips.push({ text: `Slot #${args.index}` });
          }
          headline = cleanEngineDiff(diff);
          break;
        }
        case 'city_buyout': {
          const mode = String(args.mode || '').trim().toLowerCase();
          const modeLabel = (mode === 'pop' || mode === 'population')
            ? 'Population buyout'
            : (mode === 'influence' ? 'Influence buyout' : 'Money buyout');
          chips.push({ text: modeLabel, cls: 'accent' });
          headline = cleanEngineDiff(diff);
          break;
        }
        case 'city_workers': {
          const jobLabel = j => {
            const k = String(j || '').trim().toLowerCase();
            if (k === 'food' || k === 'farmer' || k === 'farmers') return 'Farmers';
            if (k === 'industry' || k === 'worker' || k === 'workers') return 'Workers';
            if (k === 'money' || k === 'trader' || k === 'traders' || k === 'merchant' || k === 'merchants') return 'Traders';
            if (k === 'science' || k === 'scientist' || k === 'scientists' || k === 'researcher' || k === 'researchers') return 'Researchers';
            return String(j || '');
          };
          if (args.job !== undefined && args.toJob !== undefined) {
            const deltaStr = args.delta !== undefined ? ` ×${args.delta}` : '';
            chips.push({ text: `${jobLabel(args.job)} ➔ ${jobLabel(args.toJob)}${deltaStr}`, cls: 'accent' });
          } else {
            if (args.food !== undefined) chips.push({ text: `Farmers ${args.food}` });
            if (args.industry !== undefined) chips.push({ text: `Workers ${args.industry}` });
            if (args.money !== undefined) chips.push({ text: `Traders ${args.money}` });
            if (args.science !== undefined) chips.push({ text: `Researchers ${args.science}` });
          }
          headline = cleanEngineDiff(diff);
          break;
        }
        case 'move_army':
        case 'map_route': {
          if (args.armyId) chips.push({ text: `Army #${args.armyId}`, cls: 'accent' });
          const ax = parseFiniteIntCoord(args.x);
          const ay = parseFiniteIntCoord(args.y);
          if (ax !== null && ay !== null) {
            const fx = parseFiniteIntCoord(tc.fromX);
            const fy = parseFiniteIntCoord(tc.fromY);
            const fromTxt = (fx !== null && fy !== null && (fx !== ax || fy !== ay)) ? `(${fx},${fy}) ➔ ` : 'Target ';
            chips.push({ text: `${fromTxt}(${ax},${ay})`, cls: 'coord', x: ax, y: ay });
          }
          headline = cleanEngineDiff(diff);
          break;
        }
        case 'research_queue': {
          const opMap = { add: 'Add technology', replace: 'Replace research queue', top: 'Prioritize', remove: 'Remove technology', clear: 'Clear queue' };
          chips.push({ text: opMap[args.op] || 'Research plan', cls: 'accent' });
          const list = Array.isArray(args.techs) ? args.techs : (args.tech ? [args.tech] : []);
          list.slice(0, 4).forEach(t => chips.push({ text: resolveConstructibleName(t) }));
          headline = cleanEngineDiff(diff);
          break;
        }
        case 'resolve_event': {
          if (args.eventId !== undefined) chips.push({ text: `Event #${args.eventId}`, cls: 'accent' });
          if (args.choice !== undefined) chips.push({ text: `Choice: ${args.choice}` });
          headline = cleanEngineDiff(diff);
          break;
        }
        case 'send_message': {
          if (args.empireId !== undefined) chips.push({ text: `To ${empStyle(args.empireId).short}`, cls: 'accent' });
          headline = args.subject ? `“${args.subject}”` : cleanEngineDiff(diff);
          break;
        }
        case 'diplomacy': {
          if (args.empireId !== undefined) chips.push({ text: `With ${empStyle(args.empireId).short}`, cls: 'accent' });
          if (args.action) chips.push({ text: args.action });
          headline = cleanEngineDiff(diff);
          break;
        }
        case 'found_outpost':
        case 'develop_deposit': {
          const ax = parseFiniteIntCoord(args.x);
          const ay = parseFiniteIntCoord(args.y);
          if (ax !== null && ay !== null) {
            chips.push({ text: `Tile (${ax},${ay})`, cls: 'coord', x: ax, y: ay });
          }
          headline = cleanEngineDiff(diff);
          break;
        }
        case 'view_panel': {
          const tabMap = { cities: 'Cities', military: 'Military', research: 'Tech tree', diplomacy: 'Diplomacy', economy: 'Economy', civics: 'Civics', religion: 'Religion', cultures: 'Cultures', wonders: 'World Wonders' };
          chips.push({ text: tabMap[args.tab] || `View:${args.tab || 'Panel'}` });
          headline = 'Review current empire data';
          break;
        }
        case 'map_hex':
        case 'map_city':
        case 'map_pins':
        case 'map_atlas': {
          const ax = parseFiniteIntCoord(args.x);
          const ay = parseFiniteIntCoord(args.y);
          if (ax !== null && ay !== null) chips.push({ text: `Center (${ax},${ay})`, cls: 'coord', x: ax, y: ay });
          if (args.radius) chips.push({ text: `Radius ${args.radius} tiles` });
          if (args.previewItem) chips.push({ text: `Site: ${resolveConstructibleName(args.previewItem)}`, cls: 'accent' });
          if (args.type) chips.push({ text: `Search: ${args.type}` });
          headline = 'Inspect nearby tiles and yields';
          break;
        }
        default: {
          Object.entries(args).slice(0, 3).forEach(([k, v]) => {
            if (typeof v !== 'object') chips.push({ text: `${k}: ${String(v).slice(0, 24)}` });
          });
          headline = cleanEngineDiff(diff);
          break;
        }
      }
    } else {
      headline = cleanEngineDiff(diff);
    }

    return { chips, headline };
  }

  function cleanEngineDiff(diff) {
    if (!diff) return '';
    return diff
      .replace(/^SUCCESS:\s*/i, '')
      .replace(/^ERROR\s*\[[^\]]*\]:\s*/i, '')
      .replace(/^##\s+/gm, '')
      .replace(/Summary recorded to Cross-Turn Chronicle:.*$/is, '')
      .replace(/`/g, '')
      .split('\n')[0]
      .trim();
  }

  function renderVisualOperationCardHtml(tc, dataIdx = -1, inModal = false) {
    const st = empStyle(tc.empireIndex);
    const m = toolMeta(tc.toolName);
    const { chips, headline } = summarizeToolOperation(tc);
    const statusBadge = tc.succeeded
      ? `<span class="tag-ok">✓ Success</span>`
      : `<span class="tag-err">✕ ${esc(tc.errorCode || 'Rejected')}</span>`;
    const mx = parseFiniteIntCoord(tc.mapX);
    const my = parseFiniteIntCoord(tc.mapY);
    const posChip = (mx !== null && my !== null)
      ? `<span class="v-chip coord" data-hk-fly="${esc(`${mx},${my}`)}" data-hk-stop="1">📍(${mx},${my})</span>`
      : '';

    const chipsHtml = chips.map(c => {
      const cx = parseFiniteIntCoord(c.x);
      const cy = parseFiniteIntCoord(c.y);
      if (c.cls === 'coord' && cx !== null && cy !== null) {
        return `<span class="v-chip coord" data-hk-fly="${esc(`${cx},${cy}`)}" data-hk-stop="1">📍${esc(c.text)}</span>`;
      }
      return `<span class="v-chip ${esc(c.cls || '')}">${esc(c.text)}</span>`;
    }).join('');

    const bodyHtml = tc.succeeded
      ? (headline ? `<div class="voc-summary">${formatInlineHighlights(headline)}</div>` : '')
      : `<div class="voc-err-banner">${formatInlineHighlights(cleanEngineDiff(tc.stateDiffSummary) || 'Action did not pass validation')}</div>`;

    return `
      <div class="vis-op-card" style="--op-c:${tc.succeeded ? st.color : 'var(--err)'}" ${dataIdx >= 0 ? `data-opidx="${dataIdx}"` : ''}>
        <div class="voc-header">
          <div class="voc-title">
            <span class="voc-turn-tag">T${numText(tc.turn)}·R${numText(tc.round)}</span>
            <span style="color:${st.color}">${inModal ? esc(st.short) + ' · ' : ''}${esc(m.label)}</span>
          </div>
          <div style="display:flex; align-items:center; gap:5px;">
            ${posChip}
            ${statusBadge}
          </div>
        </div>
        ${chipsHtml ? `<div class="voc-chips">${chipsHtml}</div>` : ''}
        ${bodyHtml}
      </div>
    `;
  }

  function formatInlineHighlights(text) {
    let html = esc(text);
    // Turn coordinates like (40,22) or @(63,13) into clickable map jump pills!
    html = html.replace(/@?\((\d{1,2})\s*,\s*(\d{1,2})\)/g, (_, x, y) =>
      `<span class="inline-coord" data-hk-fly="${x},${y}" data-hk-stop="1">📍(${x},${y})</span>`
    );
    // Highlight signed yields / Fame rewards like +350 Fame, +69/t, -4.9/t
    html = html.replace(/([+-]\d+(?:\.\d+)?(?:\s*(?:Fame|Sci|Ind|Food|Money|Inf|\/t|%)))/gi,
      m => `<span class="inline-metric">${m}</span>`
    );
    return html;
  }

  function formatStrategicDocHtml(rawText) {
    if (!rawText || !rawText.trim()) {
      return `<div class="sdoc-para" style="color:var(--ink-tertiary)">No records</div>`;
    }

    // Split dense paragraphs on numbered roadmap markers (a), (b), (1), (2) or newlines for crisp visual cards!
    const normalized = rawText
      .replace(/\r\n/g, '\n')
      .replace(/;\s*(?=\([a-z0-9]\)\s)/gi, '\n')
      .replace(/\.\s+(?=[A-Z][A-Z0-9 _/-]{3,}:)/g, '.\n');

    const lines = normalized.split('\n').map(l => l.trim()).filter(Boolean);
    const blocks = [];

    for (const line of lines) {
      // Markdown or ALL-CAPS header check
      const headerMatch = line.match(/^(?:#+\s*)?([A-Z\u4e00-\u9fa5][A-Z0-9\u4e00-\u9fa5 _/&()-]{2,28}):\s*(.*)$/);
      if (headerMatch && headerMatch[1] === headerMatch[1].toUpperCase()) {
        blocks.push(`<div class="sdoc-section-title">${esc(headerMatch[1])}</div>`);
        if (headerMatch[2]) {
          blocks.push(`<div class="sdoc-para">${formatInlineHighlights(headerMatch[2])}</div>`);
        }
        continue;
      }

      if (/^(?:[-•*]|\([a-z0-9]+\)|\d+\.|\[T\d+\])/i.test(line)) {
        blocks.push(`<div class="sdoc-bullet">${formatInlineHighlights(line)}</div>`);
      } else {
        blocks.push(`<div class="sdoc-para">${formatInlineHighlights(line)}</div>`);
      }
    }

    return blocks.join('');
  }

  const MAX_UI_COMPARE_RUNS = 6;

  // Keep the catalog identity separate from the changing status and turn.
  function runChoiceText(identity, status, turn, limit) {
    const tag = status === 'Running' ? '● Live' : '○ Archived';
    const reading = v => Number.isSafeInteger(v) && v >= 0 ? String(v) : '—';
    return tag + ' ' + identity + ' · T' + reading(turn) + '/' + reading(limit);
  }

  function setRunChoices(select, runs) {
    const labels = runs.map(x => {
      const id = String(x.runId || '');
      const name = String(x.runName || '').trim();
      return !name ? id : name.includes(id) ? name : name + ' [' + id.slice(-12) + ']';
    });
    select.replaceChildren(...runs.map((x, i) => {
      const id = String(x.runId || '');
      const short = labels[i];
      const identity = labels.indexOf(short) === labels.lastIndexOf(short) ? short : short + ' · ' + id;
      const option = document.createElement('option');
      option.value = id;
      option.title = id;
      option.dataset.identity = identity;
      option.textContent = runChoiceText(identity, x.status, x.lastTurn, x.maxTurns);
      return option;
    }));
  }

  function refreshRunChoice(select, dash) {
    const option = select?.selectedOptions?.[0];
    if (!dash?.runId || !option?.dataset.identity || select.value !== dash.runId || option.value !== dash.runId) return;
    const label = runChoiceText(option.dataset.identity, dash.status, dash.liveTurn, dash.maxTurns);
    if (option.textContent !== label) option.textContent = label;
  }

  function getSelectedCompareRunIds() {
    const checklist = document.getElementById('compareRunsChecklist');
    if (checklist) {
      const checked = Array.from(checklist.querySelectorAll('input[type="checkbox"]:checked'))
        .map(el => el.value)
        .filter((v, i, a) => v && a.indexOf(v) === i)
        .slice(0, MAX_UI_COMPARE_RUNS);
      if (checked.length > 0) return checked;
    }
    const cmpSel = document.getElementById('compareRunSelect');
    return [state.runId || '', cmpSel?.value || ''].filter((v, i, a) => v && a.indexOf(v) === i).slice(0, MAX_UI_COMPARE_RUNS);
  }

  function refreshCompareChecklistState() {
    const checklist = document.getElementById('compareRunsChecklist');
    const selectedIds = getSelectedCompareRunIds();
    if (checklist) {
      const boxes = Array.from(checklist.querySelectorAll('input[type="checkbox"]'));
      const checkedCount = boxes.filter(b => b.checked).length;
      boxes.forEach(b => {
        b.disabled = !b.checked && checkedCount >= MAX_UI_COMPARE_RUNS;
      });
      const cntEl = document.getElementById('compareSelectedCount');
      if (cntEl) cntEl.textContent = `Selected ${checkedCount}/${MAX_UI_COMPARE_RUNS}`;
    }
    const cmpLink = document.getElementById('compareApiLink');
    if (cmpLink) {
      cmpLink.setAttribute('href', selectedIds.length ? `/api/compare?runs=${selectedIds.map(encodeURIComponent).join(',')}` : '/api/compare');
    }
  }

  function syncResearchExportControls(runsList) {
    const runId = state.runId || '';
    const q = runId ? `?run=${encodeURIComponent(runId)}` : '';
    const lbl = document.getElementById('researchExportRunLabel');
    if (lbl) lbl.textContent = runId || '--';
    const setHref = (id, path) => {
      const a = document.getElementById(id);
      if (a) a.setAttribute('href', path + q);
    };
    setHref('exportTurnsCsvLink', '/api/export/turns.csv');
    setHref('exportLlmCallsCsvLink', '/api/export/llm-calls.csv');
    setHref('exportToolCallsCsvLink', '/api/export/tool-calls.csv');
    setHref('exportActionAuditCsvLink', '/api/export/action-audit.csv');
    const cmpSel = document.getElementById('compareRunSelect');
    if (cmpSel && Array.isArray(runsList)) {
      const prev = cmpSel.value;
      cmpSel.innerHTML = runsList.map(x => `<option value="${esc(x.runId)}">${esc(x.runId)} (T${numText(x.lastTurn)}/${numText(x.maxTurns)})</option>`).join('');
      if (prev && runsList.some(x => x.runId === prev)) cmpSel.value = prev;
      else if (runsList.length > 1) cmpSel.value = runsList.find(x => x.runId !== runId)?.runId || runsList[0].runId;
      else if (runsList.length === 1) cmpSel.value = runsList[0].runId;
    }
    const checklist = document.getElementById('compareRunsChecklist');
    if (checklist && Array.isArray(runsList)) {
      const prevChecked = new Set(Array.from(checklist.querySelectorAll('input[type="checkbox"]:checked')).map(el => el.value));
      if (prevChecked.size === 0) {
        if (runId) prevChecked.add(runId);
        const peer = cmpSel?.value || runsList.find(x => x.runId !== runId)?.runId;
        if (peer && prevChecked.size < MAX_UI_COMPARE_RUNS) prevChecked.add(peer);
      }
      checklist.innerHTML = runsList.slice(0, 24).map(x => {
        const isChecked = prevChecked.has(x.runId) ? ' checked' : '';
        return `<label style="display:inline-flex; align-items:center; gap:4px; font-size:10.5px; cursor:pointer; padding:2px 6px; border:1px solid rgba(100,116,139,.25); border-radius:4px;"><input type="checkbox" value="${esc(x.runId)}"${isChecked} /><span>${esc(x.runId)} (T${numText(x.lastTurn)})</span></label>`;
      }).join('');
      checklist.querySelectorAll('input[type="checkbox"]').forEach(cb => {
        cb.onchange = () => refreshCompareChecklistState();
      });
    }
    refreshCompareChecklistState();
    syncParityControls();
  }

  async function runComparePanel() {
    const box = document.getElementById('compareRunsResult');
    if (!box) return;
    const ids = getSelectedCompareRunIds();
    if (!ids.length) { box.textContent = 'Select a match first.'; return; }
    const url = `/api/compare?runs=${ids.map(encodeURIComponent).join(',')}`;
    const cmpLink = document.getElementById('compareApiLink');
    if (cmpLink) cmpLink.setAttribute('href', url);
    box.textContent = 'Comparing matches...';
    try {
      const r = await fetch(url);
      const data = await r.json();
      if (!r.ok) { box.textContent = data?.error || `HTTP ${r.status}`; return; }
      const buildBadge = data.sameBuild === true ? 'Same build ✓' : data.sameBuild === false ? 'Different builds ⚠' : 'Build unknown';
      const xo = data.crossover;
      let xoHtml = '';
      if (xo && xo.detected) {
        const xoBadge = xo.strictComparable
          ? `Seat crossover ✓ (${esc(xo.mode || 'crossover')})`
          : `Seat crossover ⚠ (${esc(xo.mode || 'crossover')} · limited comparability)`;
        const pairedRows = Array.isArray(xo.pairedModelSummary) ? xo.pairedModelSummary.map(m => {
          const seatsStr = Array.isArray(m.seatsPlayed) ? m.seatsPlayed.map(s => 'E' + numText(s, '?')).join(',') : '-';
          const adjVal = Number.isFinite(m.meanSeatAdjustedDelta) ? `${m.meanSeatAdjustedDelta >= 0 ? '+' : ''}${numText(m.meanSeatAdjustedDelta)}` : '-';
          const peerVal = Number.isFinite(m.pairedVsPeerMeanDelta) ? `${m.pairedVsPeerMeanDelta >= 0 ? '+' : ''}${numText(m.pairedVsPeerMeanDelta)}` : '-';
          return `<tr><td>${esc(m.model)}</td><td>${seatsStr}</td><td>${numText(m.wins, '0')}</td><td>${numText(m.avgFame, '-')}</td><td>${adjVal}</td><td>${peerVal}</td><td>${numText(m.avgRank, '-')}</td></tr>`;
        }).join('') : '';
        const warnText = Array.isArray(xo.warnings) && xo.warnings.length
          ? `<div style="font-size:11px; color:#f59e0b; margin-top:2px;">⚠ ${xo.warnings.map(w => esc(w)).join(' | ')}</div>`
          : '';
        xoHtml = `<div style="margin:6px 0; padding:6px 8px; border:1px solid rgba(56,189,248,.35); border-radius:6px; background:rgba(15,23,42,.45);">
          <div style="font-weight:600; margin-bottom:4px;">${xoBadge}</div>
          ${pairedRows ? `<table style="width:100%; border-collapse:collapse; font-size:12px;"><thead><tr><th style="text-align:left;">Model</th><th style="text-align:left;">Seat</th><th style="text-align:left;">Wins</th><th style="text-align:left;">Avg. Fame</th><th style="text-align:left;">Seat-adjusted Δ</th><th style="text-align:left;">Paired win Δ</th><th style="text-align:left;">Avg. rank</th></tr></thead><tbody>${pairedRows}</tbody></table>` : ''}
          ${warnText}
        </div>`;
      }
      const rows = (data.runs || []).map(x => {
        const tok = x.tokens || {};
        const ord = x.orders || {};
        const seatList = Array.isArray(x.seats) && x.seats.length
          ? x.seats.map(s => `E${numText(s.empireIndex, '?')}${s.winner ? '★' : ''}${s.rank ? '#' + numText(s.rank) : ''}(${esc(s.model || 'AI')}:${numText(s.fame, '-')})`).join(' ')
          : Object.entries(x.seatModels || {}).map(([k, v]) => `E${esc(k)}:${esc(v)}`).join(' ');
        return `<div style="padding:4px 0; border-top:1px solid rgba(100,116,139,.18);"><strong>${esc(x.runId)}</strong> · ${esc(x.status)} · ${numText(x.turnCount, '0')} turns · Calls: ${numText(tok.llmCalls, '0')} (retries: ${numText(tok.retries, '0')}) · Tools: ${numText(ord.toolCalls, '0')} (gate rejections: ${numText(ord.gateRejections, '0')}) · ${seatList}</div>`;
      }).join('');
      box.innerHTML = `<div style="margin-bottom:4px;"><strong>${numText(data.runCount, '0')} matches compared</strong> · ${buildBadge}</div>${xoHtml}${rows}`;
    } catch {
      box.textContent = 'Comparison request failed.';
    }
  }

  function buildParityUrl() {
    const runId = state.runId || '';
    if (!runId) return '';
    const params = new URLSearchParams();
    const turnEl = document.getElementById('parityTurnInput');
    const seatEl = document.getElementById('paritySeatInput');
    const rawTurn = turnEl ? String(turnEl.value ?? '').trim() : '';
    const rawSeat = seatEl ? String(seatEl.value ?? '').trim() : '';
    if (rawTurn !== '' && /^\d+$/.test(rawTurn)) params.set('turn', rawTurn);
    if (rawSeat !== '' && /^[0-9]$/.test(rawSeat)) params.set('seat', rawSeat);
    const qs = params.toString();
    return `/api/runs/${encodeURIComponent(runId)}/parity${qs ? '?' + qs : ''}`;
  }

  function syncParityControls(clearResult = false) {
    const runId = state.runId || '';
    const lbl = document.getElementById('parityRunLabel');
    if (lbl) lbl.textContent = runId || '--';
    const link = document.getElementById('parityApiLink');
    if (link) {
      const url = buildParityUrl();
      link.setAttribute('href', url || '/api/runs');
    }
    if (clearResult) {
      const box = document.getElementById('parityResultBox');
      if (box) box.textContent = runId ? 'Match changed. Select Run audit to check again.' : 'Select a match first.';
    }
  }

  async function runParityCheck() {
    const box = document.getElementById('parityResultBox');
    if (!box) return;
    const url = buildParityUrl();
    if (!url) { box.textContent = 'Select a match first.'; return; }
    syncParityControls();
    box.textContent = 'Checking data parity and fog of war...';
    try {
      const r = await fetch(url);
      let data = null;
      try { data = await r.json(); } catch {}
      if (!r.ok || !data) {
        box.textContent = data?.error ? String(data.error) : `HTTP ${r.status}`;
        return;
      }
      const passed = data.overallPassed === true;
      const badge = passed
        ? '<span style="display:inline-block; padding:1px 7px; border-radius:4px; background:#dcfce7; color:#166534; font-weight:700;">PASS ✓</span>'
        : '<span style="display:inline-block; padding:1px 7px; border-radius:4px; background:#fee2e2; color:#991b1b; font-weight:700;">FAIL ✕</span>';
      const kpiHtml = `<div style="display:flex; flex-wrap:wrap; gap:6px; margin:6px 0;">
        <span style="padding:2px 6px; border-radius:4px; border:1px solid rgba(100,116,139,.25);">Turns: <strong>${numText(data.turnsInspected, '0')}</strong></span>
        <span style="padding:2px 6px; border-radius:4px; border:1px solid rgba(100,116,139,.25);">World view: <strong>${numText(data.turnsWithGodView, '0')}</strong></span>
        <span style="padding:2px 6px; border-radius:4px; border:1px solid rgba(100,116,139,.25);">Seats: <strong>${numText(data.seatsInspected, '0')}</strong></span>
        <span style="padding:2px 6px; border-radius:4px; border:1px solid rgba(100,116,139,.25);">FrameΔ: <strong>${numText(data.frameMismatchCount, '0')}</strong></span>
        <span style="padding:2px 6px; border-radius:4px; border:1px solid rgba(100,116,139,.25);">YieldΔ: <strong>${numText(data.yieldMismatchCount, '0')}</strong></span>
        <span style="padding:2px 6px; border-radius:4px; border:1px solid rgba(100,116,139,.25);">FoW: <strong>${numText(data.fowViolationCount, '0')}</strong></span>
      </div>`;
      const turns = Array.isArray(data.turns) ? data.turns : [];
      const turnRows = turns.map(t => {
        const tPass = t.passed === true;
        const openAttr = tPass ? '' : ' open';
        const tBadge = tPass
          ? '<span style="color:#16a34a; font-weight:700;">PASS</span>'
          : '<span style="color:#dc2626; font-weight:700;">FAIL</span>';
        const tIssuesHtml = Array.isArray(t.turnIssues) && t.turnIssues.length
          ? `<div style="color:#dc2626; margin:3px 0;">${t.turnIssues.map(msg => `<div>• ${esc(msg)}</div>`).join('')}</div>`
          : '';
        const seatsHtml = (Array.isArray(t.seats) ? t.seats : []).map(s => {
          const sPass = s.passed === true;
          const sTone = sPass ? '#16a34a' : '#dc2626';
          const fList = Array.isArray(s.frameIssues) ? s.frameIssues : [];
          const yList = Array.isArray(s.yieldMismatches) ? s.yieldMismatches : [];
          const vList = Array.isArray(s.fowViolations) ? s.fowViolations : [];
          const details = [
            ...fList.map(msg => `<div style="color:#b45309;">[Frame] ${esc(msg)}</div>`),
            ...yList.map(m => `<div style="color:#b45309;">[Yield] ${esc(m.metric)}: god=${numText(m.godValue)} vs seat=${numText(m.seatValue)} (Δ=${numText(m.delta)})</div>`),
            ...vList.map(msg => `<div style="color:#dc2626;">[FoW] ${esc(msg)}</div>`)
          ].join('');
          return `<div style="margin-top:4px; padding-left:8px; border-left:2px solid ${sTone};">
            <div><strong>E${numText(s.empireIndex, '?')}</strong> · <span style="color:${sTone}; font-weight:700;">${sPass ? 'PASS' : 'FAIL'}</span> · Frame=${numText(s.seatSandboxFrame, '—')} (Δ=${numText(s.frameDelta, '—')})</div>
            ${details}
          </div>`;
        }).join('');
        return `<details${openAttr} style="margin-top:5px; padding:4px 6px; border:1px solid rgba(100,116,139,.22); border-radius:4px;">
          <summary style="cursor:pointer;">T${numText(t.turn)} (${esc(t.turnDir || '')}) · ${tBadge} · World=${esc(t.godSource || 'none')} · Frame=${numText(t.frameMismatchCount, '0')} · Yield=${numText(t.yieldMismatchCount, '0')} · FoW=${numText(t.fowViolationCount, '0')}</summary>
          ${tIssuesHtml}${seatsHtml || '<div style="margin-top:3px; color:var(--ink-tertiary);">No seat snapshots</div>'}
        </details>`;
      }).join('');
      const noTurnsHint = turns.length === 0 ? '<div style="color:var(--ink-tertiary);">No turn snapshots match these filters.</div>' : '';
      box.innerHTML = `<div>${badge} <strong style="margin-left:4px;">${esc(data.runId)}</strong></div>${kpiHtml}${noTurnsHint}${turnRows}`;
    } catch {
      box.textContent = 'Parity Audit request failed.';
    }
  }

  // ==================== DATA SYNC & UI PATCHING ====================
  async function fetchRuns() {
    try {
      const r = await fetch('/api/runs?limit=100');
      if (!r.ok) return;
      const runs = await r.json();
      const sel = document.getElementById('runSelect');
      setRunChoices(sel, runs);
      if (!state.runId && runs.length > 0) state.runId = runs[0].runId;
      if (state.runId) sel.value = state.runId;
      syncResearchExportControls(runs);
    } catch {}
  }

  // ==================== TIMELINE ARCHIVE & FAST EVOLUTION REPLAY ENGINE ====================
  function mergeTimelineDelta(delta) {
    const tl = state.timeline;
    if (!tl || !Array.isArray(tl.frames)) {
      state.timeline = delta;
      return;
    }

    const defIndex = new Map();
    for (let i = 0; i < (tl.defs || []).length; i++) defIndex.set(tl.defs[i], i);
    const nameIndex = new Map();
    for (let i = 0; i < (tl.names || []).length; i++) nameIndex.set(tl.names[i], i);

    const mapDef = (localId) => {
      const s = delta.defs?.[localId] ?? '';
      let id = defIndex.get(s);
      if (id === undefined) { id = tl.defs.length; tl.defs.push(s); defIndex.set(s, id); }
      return id;
    };
    const mapName = (localId) => {
      const s = delta.names?.[localId] ?? '';
      let id = nameIndex.get(s);
      if (id === undefined) { id = tl.names.length; tl.names.push(s); nameIndex.set(s, id); }
      return id;
    };

    const existingIdxByTurn = new Map();
    for (let i = 0; i < tl.frames.length; i++) existingIdxByTurn.set(tl.frames[i].t, i);

    for (const f of (delta.frames || [])) {
      const remapped = {
        t: f.t,
        e: (f.e || []).map(row => {
          const r = row.slice();
          r[1] = mapName(r[1]);
          r[2] = mapName(r[2]);
          r[3] = mapName(r[3]);
          r[4] = mapName(r[4]);
          return r;
        }),
        r: f.r || [],
        s: (f.s || []).map(row => {
          const r = row.slice();
          r[6] = mapName(r[6]);
          return r;
        }),
        d: (f.d || []).map(row => {
          const r = row.slice();
          r[3] = mapDef(r[3]);
          r[4] = mapName(r[4]);
          return r;
        }),
        a: f.a || []
      };
      const exIdx = existingIdxByTurn.get(f.t);
      if (exIdx !== undefined) tl.frames[exIdx] = remapped;
      else {
        tl.frames.push(remapped);
        existingIdxByTurn.set(f.t, tl.frames.length - 1);
      }
    }

    if ((delta.frames || []).length > 0) {
      tl.frames.sort((a, b) => a.t - b.t);
    }
    tl.indexing = !!delta.indexing;
    tl.readyCount = Math.max(tl.readyCount || 0, delta.readyCount || tl.frames.length);
    tl.totalCount = Math.max(tl.totalCount || 0, delta.totalCount || tl.frames.length);
    if (delta.minTurn > 0 && (!tl.minTurn || delta.minTurn < tl.minTurn)) tl.minTurn = delta.minTurn;
    if (delta.maxTurn > 0 && delta.maxTurn > (tl.maxTurn || 0)) tl.maxTurn = delta.maxTurn;
  }

  async function fetchTimeline(silent = false, forceFull = false) {
    if (state.timelinePolling) return;
    state.timelinePolling = true;
    try {
      const canDelta = !forceFull
        && state.timeline
        && state.timeline.runId === state.runId
        && !state.timeline.indexing
        && state.timeline.maxTurn > 0
        && Array.isArray(state.timeline.frames)
        && state.timeline.frames.length > 0;

      const params = [];
      if (state.runId) params.push(`runId=${encodeURIComponent(state.runId)}`);
      if (canDelta) params.push(`afterTurn=${state.timeline.maxTurn}`);
      const q = params.length > 0 ? `?${params.join('&')}` : '';

      const res = await fetch(`/api/timeline${q}`);
      if (!res.ok) return;
      const data = await res.json();
      if (!data || data.runId !== state.runId || !Array.isArray(data.frames)) return;

      if (canDelta && data.incremental) {
        mergeTimelineDelta(data);
      } else {
        state.timeline = data;
      }
      updateScrubberVisuals();

      if (data.indexing) {
        if (state.timelinePollTimer) clearTimeout(state.timelinePollTimer);
        state.timelinePollTimer = setTimeout(() => fetchTimeline(true, !canDelta), 950);
      } else if (state.pendingPlayOnTimelineReady && state.timeline?.frames?.length > 0) {
        state.pendingPlayOnTimelineReady = false;
        startReplayFromBeginningOrCurrent();
      }
    } catch (err) {
      if (!silent) console.warn('fetchTimeline error:', err);
    } finally {
      state.timelinePolling = false;
    }
  }

  function decodeTimelineFrame(tl, idx) {
    const raw = tl?.frames?.[idx];
    if (!raw) return null;
    const defs = tl.defs || [];
    const names = tl.names || [];
    const prevRaw = idx > 0 ? tl.frames[idx - 1] : null;
    const prevFame = new Map();
    if (prevRaw?.e && prevRaw.t + 1 === raw.t) {
      for (const row of prevRaw.e) prevFame.set(row[0], row[6]);
    }

    const terrStatsByEmp = new Map();
    for (const tuple of (raw.r || [])) {
      const empId = tuple[1], isCity = !!tuple[2];
      if (empId < 0) continue;
      let st = terrStatsByEmp.get(empId);
      if (!st) { st = { cityTerrs: 0, outpostTerrs: 0 }; terrStatsByEmp.set(empId, st); }
      if (isCity) st.cityTerrs++; else st.outpostTerrs++;
    }

    const empires = (raw.e || []).map(row => {
      const empIdx = row[0];
      const fame = row[6] ?? null;
      const delta = Number.isFinite(fame) && Number.isFinite(prevFame.get(empIdx)) ? fame - prevFame.get(empIdx) : null;
      const tStat = terrStatsByEmp.get(empIdx) || { cityTerrs: 0, outpostTerrs: 0 };
      return {
        empireIndex: empIdx,
        currentFactionLocalizedName: names[row[1]] || '',
        empireName: names[row[1]] || '',
        personaName: names[row[2]] || '',
        primaryColor: names[row[3]] || '',
        affinityOrientation: names[row[4]] || '',
        eraIndex: row[5] ?? null,
        fame,
        fameDelta: delta,
        cityCount: row[7] ?? null,
        cityCap: row[8] ?? null,
        territoryCount: row[9] ?? 0,
        cityTerrCount: tStat.cityTerrs,
        outpostTerrCount: tStat.outpostTerrs,
        armyCount: row[10] ?? 0,
        combatStrength: row[11] ?? null,
        moneyStock: row[12] ?? null,
        moneyNet: row[13] ?? null,
        influenceStock: row[14] ?? null,
        influenceNet: row[15] ?? null,
        researchNet: row[16] ?? null,
        stability: row[17] ?? null,
        eraStarsCount: row[18] ?? null,
        eraStarsRequired: row[19] ?? null,
        fameRank: row[20] ?? null
      };
    });

    const settlements = (raw.s || []).map(row => ({
      empireIndex: row[0],
      col: row[1],
      row: row[2],
      status: row[3] ? 'City' : 'Outpost',
      isCapital: !!row[4],
      population: row[5] ?? 0,
      name: names[row[6]] || ''
    }));

    const districts = (raw.d || []).map(row => ({
      col: row[0],
      row: row[1],
      empireIndex: row[2],
      definitionName: defs[row[3]] || '',
      name: names[row[4]] || defs[row[3]] || '',
      isAdministrative: !!row[5],
      isExploitation: false,
      settlementName: ''
    }));

    const armies = (raw.a || []).map(row => ({
      empireIndex: row[0],
      col: row[1],
      row: row[2],
      strength: row[3] ?? 0,
      unitCount: row[4] ?? null,
      guid: ''
    }));

    return {
      t: raw.t,
      empires,
      territories: raw.r || [],
      settlements,
      districts,
      armies
    };
  }

  function findNearestFrameIndex(targetTurn) {
    const frames = state.timeline?.frames;
    if (!frames || frames.length === 0) return -1;
    let lo = 0, hi = frames.length - 1;
    while (lo < hi) {
      const mid = (lo + hi) >> 1;
      if (frames[mid].t < targetTurn) lo = mid + 1;
      else hi = mid;
    }
    if (lo > 0 && Math.abs(frames[lo - 1].t - targetTurn) < Math.abs(frames[lo].t - targetTurn)) {
      return lo - 1;
    }
    return lo;
  }

  function applyReplayFrameToGrid(frame) {
    if (!frame || !state.cells) return;

    // 1. Update dynamic empire names & native in-game PrimaryColors for that historical era!
    syncDynamicEmpiresFromList(frame.empires);

    // 2. Apply historical territory ownership & City-vs-Outpost flags
    const terrMap = new Map();
    state.activeTerritoryOwners.clear();
    for (const tuple of frame.territories) {
      const tIdx = tuple[0], owner = tuple[1], isCity = !!tuple[2];
      if (owner >= 0) {
        terrMap.set(tIdx, { owner, isCity });
        state.activeTerritoryOwners.set(tIdx, owner);
      }
    }

    for (let i = 0; i < state.cells.length; i++) {
      const cell = state.cells[i];
      if (cell.isWater) continue;
      const info = terrMap.get(cell.terr);
      if (info) {
        cell.owner = info.owner;
        cell.isCityOwned = info.isCity;
      } else {
        cell.owner = -1;
        cell.isCityOwned = false;
      }
    }

    // 3. Re-index historical districts & armies for instant hover tooltips and fast urban baking
    state.districtsByHex.clear();
    for (const d of frame.districts) {
      state.districtsByHex.set(`${d.col},${d.row}`, d);
    }
    state.armiesByHex.clear();
    for (const a of frame.armies) {
      state.armiesByHex.set(`${a.col},${a.row}`, a);
    }

    state.urbanCanvasDirty = true;
    state.empireGeomDirty = true;
    markMapDirty();
  }

  function applyReplayFrameByIndex(idx) {
    const tl = state.timeline;
    if (!tl || !tl.frames || idx < 0 || idx >= tl.frames.length) return;
    if (state.replayMode && state.replayFrameIdx === idx && state.replayFrame) return;

    const decoded = decodeTimelineFrame(tl, idx);
    if (!decoded) return;

    state.replayMode = true;
    state.replayFrameIdx = idx;
    state.replayTurn = decoded.t;
    state.replayFrame = decoded;

    applyReplayFrameToGrid(decoded);
    state.sigScoreboard = '';
    patchTopHeaderAndScoreboard();
    if (state.dockOpen && state.activePane === 'paneOverview') {
      drawPrecisionChart();
    }
  }

  function enterReplayTurn(targetTurn) {
    const frames = state.timeline?.frames;
    if (!frames || frames.length === 0) {
      fetchTimeline();
      return;
    }
    const idx = findNearestFrameIndex(targetTurn);
    if (idx < 0) return;
    applyReplayFrameByIndex(idx);
  }

  function exitReplayMode() {
    if (!state.replayMode && !state.replayPlaying) return;
    state.replayMode = false;
    state.replayPlaying = false;
    state.replayFrameIdx = -1;
    state.replayFrame = null;
    state.pendingPlayOnTimelineReady = false;

    if (state.dashboard) {
      syncDynamicEmpiresFromList(state.dashboard.empires || []);
      state.lastBakedUrbanSig = '';
      state.lastBakedTerrSig = '';
      syncSpatialEntityIndices();
      state.urbanCanvasDirty = true;
      state.empireGeomDirty = true;
      markMapDirty();
      state.sigScoreboard = '';
      patchTopHeaderAndScoreboard();
      if (state.dockOpen && state.activePane === 'paneOverview') {
        drawPrecisionChart();
      }
    }
  }

  function startReplayFromBeginningOrCurrent() {
    const frames = state.timeline?.frames;
    if (!frames || frames.length === 0) {
      state.pendingPlayOnTimelineReady = true;
      fetchTimeline();
      return;
    }
    if (!state.replayMode || state.replayFrameIdx >= frames.length - 1) {
      applyReplayFrameByIndex(0);
    }
    state.replayPlaying = true;
    state.replayLastStepTs = performance.now();
    updateScrubberVisuals();
  }

  function toggleReplayPlay() {
    if (state.replayPlaying) {
      state.replayPlaying = false;
      updateScrubberVisuals();
      return;
    }
    startReplayFromBeginningOrCurrent();
  }

  function cycleReplaySpeed() {
    const speeds = [2, 4, 8, 16];
    const nextIdx = (speeds.indexOf(state.replaySpeed) + 1) % speeds.length;
    state.replaySpeed = speeds[nextIdx];
    const btn = document.getElementById('replaySpeedBtn');
    if (btn) btn.textContent = `${state.replaySpeed}×`;
  }

  function updateScrubberVisuals() {
    const d = state.dashboard;
    if (!d) return;
    const maxTurns = Math.max(1, d.maxTurns || 600);
    const liveTurn = Math.max(1, d.liveTurn || 1);
    const tl = state.timeline;
    const availMaxTurn = (tl && tl.maxTurn > 0) ? Math.max(liveTurn, tl.maxTurn) : liveTurn;

    const displayTurn = state.replayMode ? state.replayTurn : liveTurn;
    const availPct = Math.min(100, Math.round((availMaxTurn / maxTurns) * 1000) / 10);
    const curPct = Math.min(100, Math.round((displayTurn / maxTurns) * 1000) / 10);

    const barAvail = document.getElementById('turnBarAvail');
    const barInner = document.getElementById('turnBarInner');
    const thumb = document.getElementById('turnScrubberThumb');
    const playBtn = document.getElementById('replayPlayBtn');
    const speedBtn = document.getElementById('replaySpeedBtn');
    const returnBtn = document.getElementById('returnLiveBtn');
    const etaLbl = document.getElementById('turnEtaLabel');
    const pill = document.getElementById('liveStatusPill');
    const pillTxt = document.getElementById('liveStatusText');
    const numLbl = document.getElementById('turnNumLabel');

    if (barAvail) barAvail.style.width = `${availPct}%`;
    if (barInner) barInner.style.width = `${curPct}%`;
    if (thumb) thumb.style.left = `${curPct}%`;
    if (speedBtn) speedBtn.textContent = `${state.replaySpeed}×`;

    if (playBtn) {
      playBtn.textContent = state.replayPlaying ? '⏸' : '▶';
      playBtn.classList.toggle('playing', state.replayPlaying);
    }

    if (state.replayMode) {
      if (numLbl) numLbl.textContent = `Replay T${displayTurn} / ${liveTurn}`;
      if (returnBtn) returnBtn.style.display = 'inline-flex';
      if (etaLbl) etaLbl.style.display = 'none';
      if (pill) pill.classList.add('replay-mode');
      if (pillTxt) pillTxt.textContent = state.replayPlaying ? `Replay · ${state.replaySpeed}×` : `Replay · T${displayTurn}`;
    } else {
      const pct = Math.min(100, Math.round((liveTurn / maxTurns) * 1000) / 10);
      if (numLbl) numLbl.textContent = `Turn ${liveTurn} / ${maxTurns} (${pct}%)`;
      if (returnBtn) returnBtn.style.display = 'none';
      if (etaLbl) {
        etaLbl.style.display = '';
        const etaM = d.kpis.etaMinutes;
        const etaTxt = etaM >= 60 ? `Remaining: ${(etaM / 60).toFixed(1)}h` : `Remaining: ${Math.round(etaM)}m`;
        etaLbl.textContent = d.status === 'Running' ? `${d.kpis.recentPaceSeconds}s/turn · ${etaTxt}` : d.status;
      }
      if (pill) pill.classList.remove('replay-mode');
      if (pillTxt) pillTxt.textContent = d.status === 'Running' ? 'Live' : d.status;
    }
  }

  // The operator's global sequence is not a seat's inbox. Never merge records
  // from two scopes, even if the counts, selected empire or run folder agree.
  function telegramScopeKey(data) {
    const s = data?.telegramScope;
    if (!s || ![s.runId, s.gameId, s.loadId].every(v => typeof v === 'string' && v.trim()) ||
        data.runId !== s.runId || s.runId !== state.runId || !Number.isSafeInteger(s.seats) || s.seats < 1) return '';
    return JSON.stringify([s.runId, s.gameId, s.loadId, s.seats]);
  }

  function verifiedTelegramRows(data, scope) {
    if (!scope || telegramScopeKey(data) !== scope || !Array.isArray(data.telegrams) ||
        data.telegrams.length !== data.totalCount) return false;
    let lastId = null;
    let lastTurn = null;
    for (const item of data.telegrams) {
      const id = item?.telegramId;
      if (typeof id !== 'string' || !/^[1-9][0-9]{0,18}$/.test(id) ||
          (id.length === 19 && id > '9223372036854775807') ||
          (lastId && (id.length > lastId.length || id.length === lastId.length && id >= lastId))) return false;
      const { senderEmpireIndex:from, recipientEmpireIndex:to, turn } = item;
      const seats = data.telegramScope.seats;
      if (!Number.isSafeInteger(turn) || turn < 0 || (lastTurn !== null && turn > lastTurn) ||
          !Number.isSafeInteger(from) || from < 0 || from >= seats ||
          !Number.isSafeInteger(to) || to < -1 || to >= seats || to === from ||
          item.isPublicBroadcast !== (to === -1) || typeof item.message !== 'string' || !item.message.trim()) return false;
      lastTurn = turn;
      lastId = id;
    }
    return true;
  }

  function currentTelegrams() {
    return state.telegramKey && state.telegramKey === telegramScopeKey(state.dashboard) ? state.telegrams : [];
  }

  function clearTelegrams() {
    state.telegrams = [];
    state.telegramKey = '';
    state.loadedTelegramCount = -1;
    state.telegramsFetching = null;
    state.telegramPageKey = '';
    if (state.selectedDiploArc) markMapDirty();
    state.selectedDiploArc = null;
    state.sigDiplomacy = '';
    state.sigDiploGantt = '';
    state.diploRowHitboxes = [];
    document.getElementById('diplomacyList')?.replaceChildren();
    const title = document.getElementById('diploTelegramTitle');
    if (title) title.textContent = 'Verified messages';
    const canvas = document.getElementById('diploGanttCanvas');
    if (canvas) canvas.getContext('2d')?.clearRect(0, 0, canvas.width, canvas.height);
  }

  async function fetchTelegramsIfNeeded(force = false) {
    const scope = telegramScopeKey(state.dashboard);
    if (!scope) { clearTelegrams(); return; }
    if (state.telegramKey !== scope) clearTelegrams();
    state.telegramKey = scope;
    const expected = state.dashboard?.kpis?.totalTelegrams;
    if (!force && Number.isSafeInteger(expected) && expected >= 0 && expected === state.loadedTelegramCount) return;
    if (state.telegramsFetching) return;
    const ticket = {};
    state.telegramsFetching = ticket;
    const current = () => state.telegramsFetching === ticket && telegramScopeKey(state.dashboard) === scope;
    try {
      const res = await fetch(`/api/telegrams?runId=${encodeURIComponent(state.runId)}`);
      const data = res.ok ? await res.json() : null;
      if (!current()) return;
      if (!verifiedTelegramRows(data, scope)) { clearTelegrams(); return; }
      state.telegrams = data.telegrams;
      state.loadedTelegramCount = data.totalCount;
      state.sigDiplomacy = '';
      state.sigDiploGantt = '';
      if (state.dockOpen && state.activePane === 'paneDiplomacy') patchDiplomacyPane();
    } catch {
      if (current()) clearTelegrams();
    } finally {
      if (state.telegramsFetching === ticket) state.telegramsFetching = null;
    }
  }

  async function fetchFeedbacksIfNeeded(force = false) {
    const expected = state.dashboard?.kpis?.totalFeedbacks ?? -1;
    if (!force && expected >= 0 && expected === state.loadedFeedbackCount) return;
    if (state.feedbacksFetching) return;
    state.feedbacksFetching = true;
    try {
      const q = state.runId ? `?runId=${encodeURIComponent(state.runId)}` : '';
      const res = await fetch(`/api/feedbacks${q}`);
      if (!res.ok) return;
      const data = await res.json();
      if (data?.runId === state.runId && Array.isArray(data.feedbacks)) {
        state.feedbacks = data.feedbacks;
        state.loadedFeedbackCount = data.totalCount ?? data.feedbacks.length;
        state.sigFeedback = '';
        if (state.dockOpen && state.activePane === 'paneAudit') patchAuditPane();
      }
    } catch {}
    finally { state.feedbacksFetching = false; }
  }

  async function fetchTurnHistoryIfNeeded(force = false) {
    const expected = state.dashboard?.kpis?.totalTurnsCompleted ?? -1;
    if (!force && expected >= 0 && expected === state.loadedTurnHistoryCount) return;
    if (state.turnHistoryFetching) return;
    state.turnHistoryFetching = true;
    try {
      const q = state.runId ? `?runId=${encodeURIComponent(state.runId)}` : '';
      const res = await fetch(`/api/turn-history${q}`);
      if (!res.ok) return;
      const data = await res.json();
      if (data?.runId === state.runId && Array.isArray(data.turnHistory)) {
        state.turnHistory = data.turnHistory;
        state.loadedTurnHistoryCount = data.totalCount ?? data.turnHistory.length;
        state.sigChartRender = '';
        if (state.dockOpen && state.activePane === 'paneOverview') drawPrecisionChart();
      }
    } catch {}
    finally { state.turnHistoryFetching = false; }
  }

  async function syncTelemetry() {
    if (state.syncInFlight) return;
    const task = {};
    state.syncInFlight = task;
    try {
      const q = state.runId ? `?runId=${encodeURIComponent(state.runId)}&lite=1` : '?lite=1';
      const res = await fetch(`/api/dashboard${q}`);
      const dash = res.ok ? await res.json() : null;
      if (state.syncInFlight !== task) return;
      if (!dash?.runId || state.runId && state.runId !== dash.runId) {
        clearTelegrams();
        return;
      }
      if (!state.runId) state.runId = dash.runId;
      if (telegramScopeKey(dash) !== telegramScopeKey(state.dashboard)) clearTelegrams();
      state.dashboard = dash;
      const qBase = `?runId=${encodeURIComponent(dash.runId)}`;

      // Dynamically sync live empire names, native in-game PrimaryColors, era info, and selector buttons!
      syncDynamicEmpires(dash);
      syncDynamicEmpireSelectors();

      refreshRunChoice(document.getElementById('runSelect'), dash);

      const calls = dash.recentToolCalls || [];
      if (calls.length > 0) {
        const maxSeq = calls[0].seq || 0;
        if (state.lastSeenToolSeq > 0 && maxSeq > state.lastSeenToolSeq) {
          const born = performance.now();
          for (const c of calls.filter(x => x.seq > state.lastSeenToolSeq && x.mapX >= 0).slice(0, 6)) {
            state.ripples.push({ col: c.mapX, row: c.mapY, ok: c.succeeded, born, dur: 2400 });
          }
          markMapDirty();
        }
        state.lastSeenToolSeq = Math.max(state.lastSeenToolSeq, maxSeq);
      }

      if (!state.replayMode) {
        syncSpatialEntityIndices();
      }

      const completedT = dash.kpis?.totalTurnsCompleted ?? -1;
      const completedChanged = completedT !== state.lastCompletedTurns;

      // NEVER re-fetch 2.67MB /api/map or re-bake static 10MP terrain once the planet is 100% explored!
      const totalGridCells = state.ww * state.wh;
      const mapFullyExplored = !!state.worldMap && state.mapExploredCount >= totalGridCells;
      const shouldFetchMap = !state.worldMap
        || (!mapFullyExplored && !state.replayMode && completedChanged && (state.lastMapTurn < 0 || Math.abs(dash.liveTurn - state.lastMapTurn) >= 2));

      if (shouldFetchMap) {
        const mr = await fetch(`/api/map${qBase}`);
        if (state.syncInFlight !== task) return;
        if (mr.ok) {
          const nextMap = await mr.json();
          if (state.syncInFlight !== task || dash !== state.dashboard) return;
          const nextExplored = (nextMap.HexCells || []).length;
          const hadMap = !!state.worldMap;
          state.worldMap = nextMap;
          state.lastMapTurn = dash.liveTurn;
          state.lastCompletedTurns = completedT;
          if (!hadMap || nextExplored > state.mapExploredCount) {
            rebuildPlanetGrid();
            if (!state.cam.initialized) fitInhabitedWorld(true);
          }
        }
      } else if (completedChanged) {
        state.lastCompletedTurns = completedT;
      }

      // Incrementally refresh timeline (delta ~4KB afterTurn!) & stagger analytics so heavy parses never collide!
      const needInitTimeline = !state.timeline || state.timeline.runId !== state.runId;
      if (needInitTimeline || completedChanged) {
        fetchTimeline(true, needInitTimeline);
      }
      const needInitAnalytics = !state.analytics || state.analytics.runId !== state.runId;
      if (needInitAnalytics) {
        fetchAnalytics(true);
      } else if (completedChanged) {
        if (state.analyticsStaggerTimer) clearTimeout(state.analyticsStaggerTimer);
        state.analyticsStaggerTimer = setTimeout(() => {
          state.analyticsStaggerTimer = null;
          fetchAnalytics(true);
        }, 650);
      }

      // On-demand lightweight fetches ONLY for active pane or needed metric!
      if (state.dockOpen && state.activePane === 'paneDiplomacy') {
        fetchTelegramsIfNeeded();
      }
      if (state.dockOpen && state.activePane === 'paneAudit') {
        fetchFeedbacksIfNeeded();
      }
      if (state.dockOpen && state.activePane === 'paneOverview' && (state.chartMetric === 'turnElapsed' || !state.analytics?.series?.length)) {
        fetchTurnHistoryIfNeeded();
      }

      patchTopHeaderAndScoreboard();
      patchLiveTicker();

      // Only patch the currently visible dock pane — zero wasted DOM/canvas work on hidden tabs!
      if (state.dockOpen) {
        if (state.activePane === 'paneOverview') patchOverviewPane();
        else if (state.activePane === 'paneInstitutions') patchInstitutionsPane();
        else if (state.activePane === 'paneDynasty') patchDynastyPane();
        else if (state.activePane === 'paneDiplomacy') patchDiplomacyPane();
        else if (state.activePane === 'paneAudit') patchAuditPane();
      }
    } catch (err) {
      console.warn('syncTelemetry error:', err);
    } finally {
      if (state.syncInFlight === task) state.syncInFlight = false;
    }
  }

  async function fetchAnalytics(silent = false) {
    if (state.analyticsPolling) return;
    state.analyticsPolling = true;
    const run = state.runId;
    const scope = telegramScopeKey(state.dashboard);
    try {
      const q = state.runId ? `?runId=${encodeURIComponent(state.runId)}` : '';
      const res = await fetch(`/api/analytics${q}`);
      if (!res.ok) return;
      const data = await res.json();
      if (!data || run !== state.runId || data.runId !== run || scope !== telegramScopeKey(state.dashboard)) return;

      state.analytics = data;
      const badge = document.getElementById('analyticsStatusBadge');
      if (badge) {
        badge.textContent = data.indexing
          ? `Indexing events ${data.readyCount}/${data.totalCount}…`
          : `Linked events for ${data.readyCount} turns`;
      }

      if (data.indexing) {
        if (state.analyticsPollTimer) clearTimeout(state.analyticsPollTimer);
        state.analyticsPollTimer = setTimeout(() => fetchAnalytics(true), 850);
      }

      state.sigInstitutions = '';
      state.sigDiplomacy = '';
      state.sigDiploGantt = '';
      state.sigChartRender = '';
      if (state.dockOpen && state.activePane === 'paneOverview') drawPrecisionChart();
      if (state.dockOpen && state.activePane === 'paneInstitutions') patchInstitutionsPane();
      if (state.dockOpen && state.activePane === 'paneDiplomacy') patchDiplomacyPane();
    } catch (err) {
      if (!silent) console.warn('fetchAnalytics error:', err);
    } finally {
      state.analyticsPolling = false;
    }
  }

  async function fetchEmpireBrain(empIdx) {
    try {
      const run = state.runId;
      const scope = telegramScopeKey(state.dashboard);
      const res = await fetch(`/api/empire-brain?runId=${encodeURIComponent(run)}&empireIndex=${empIdx}`);
      if (!res.ok) return;
      const data = await res.json();
      if (run !== state.runId || scope !== telegramScopeKey(state.dashboard)) return;
      state.brainData[empIdx] = data;
      patchBrainReader();
    } catch {}
  }

  function patchTopHeaderAndScoreboard() {
    const d = state.dashboard;
    if (!d) return;

    updateScrubberVisuals();

    const activeEmpires = getActiveEmpires();
    const empCount = activeEmpires.length;
    const brandHeading = document.getElementById('brandHeading');
    if (brandHeading && empCount > 0) {
      brandHeading.textContent = `Live map · ${empCount} empires`;
    }

    const sig = JSON.stringify([state.replayMode, state.replayTurn, activeEmpires.map(e => [e.empireIndex, e.currentFactionLocalizedName, e.empireName, e.primaryColor, e.eraIndex, e.fame, e.fameDelta, e.fameRank, e.eraStarsCount, e.eraStarsRequired, e.cityCount, e.cityCap, e.territoryCount, e.moneyStock, e.moneyNet, e.influenceStock, e.influenceNet, e.researchNet, e.combatStrength, e.stability, e.activity, state.selectedEmp, state.activePane])]);
    if (sig === state.sigScoreboard) return;
    state.sigScoreboard = sig;

    const board = document.getElementById('dynastyScoreboard');
    if (empCount > 0 && window.innerWidth > 1060) {
      board.style.gridTemplateColumns = `repeat(${Math.min(4, empCount)}, minmax(0, 1fr))`;
    }
    board.innerHTML = activeEmpires.map((e, idx) => {
      const st = empStyle(e.empireIndex);
      const act = e.activity || {};
      const m = act.lastToolName ? toolMeta(act.lastToolName) : null;

      let liveHtml = `<span style="color:var(--ink-tertiary)">Standby</span>`;
      if (state.replayMode) {
        const cTerr = numText(e.cityTerrCount, '0');
        const oTerr = e.outpostTerrCount ?? 0;
        liveHtml = `<span style="color:#b45309; font-weight:600;">Replay T${numText(state.replayTurn)} · City territories ${cTerr}${oTerr > 0 ? ` · Outposts ${numText(oTerr, '0')}` : ''}</span>`;
      } else if (act.endedTurn) {
        liveHtml = `<span style="color:var(--ok)">✓ Turn complete (${numText(act.turnToolCalls, '0')} calls)</span>`;
      } else if (act.round > 0) {
        const mark = act.lastToolSucceeded == null ? '<span style="color:var(--ink-tertiary)">—</span>' : (act.lastToolSucceeded ? '<span style="color:var(--ok)">✓</span>' : '<span style="color:var(--err)">✕</span>');
        liveHtml = `<span>Round ${numText(act.round)} · ${m ? esc(m.label) : 'Thinking'} ${mark}</span>`;
      }

      const starLabel = `${numText(e.eraStarsCount)}/${numText(e.eraStarsRequired)}`;
      const pips = Number.isInteger(e.eraStarsCount) && Number.isInteger(e.eraStarsRequired) &&
        e.eraStarsRequired > 0 && e.eraStarsRequired <= 32 && e.eraStarsCount <= e.eraStarsRequired
        ? Array.from({ length: e.eraStarsRequired }, (_, i) => `<i class="star-pip ${i < e.eraStarsCount ? 'filled' : ''}"></i>`).join('')
        : starLabel;
      const isSel = state.activePane === 'paneDynasty' && state.selectedEmp === e.empireIndex;

      return `
        <div class="dynasty-card ${isSel ? 'selected-emp' : ''}" style="--emp-c:${st.color}; border-left-color:${st.rawHex}" data-empcard="${numText(e.empireIndex)}">
          <div class="dc-header">
            <div class="dc-title-group">
              <span class="dc-rank">#${rankLabel(e)}</span>
              <span class="dc-dynasty-name">${esc(e.currentFactionLocalizedName || st.short)} · ${esc(e.personaName)}</span>
              <span class="dc-era-badge" title="Era ${numText(e.eraIndex)}">E${numText(e.eraIndex)}</span>
              <span class="dc-affinity">${esc(AFFINITY_LABELS[e.affinityOrientation] || e.affinityOrientation)}</span>
            </div>
            <div class="dc-fame-group">
              ${e.fameDelta > 0 ? `<span class="dc-fame-delta">+${numText(Math.round(e.fameDelta))}</span>` : ''}
              <span class="dc-fame-val">${reading(e.fame)}</span>
            </div>
          </div>

          <div class="dc-metrics-strip">
            <div class="dm-col"><span class="dm-k">Cities / territory</span><span class="dm-v">${numText(e.cityCount)}/${numText(e.cityCap)} · ${numText(e.territoryCount)}</span></div>
            <div class="dm-col"><span class="dm-k">Treasury (net)</span><span class="dm-v">${reading(e.moneyStock)} <small class="dm-net ${e.moneyNet < 0 ? 'neg' : ''}">${signed(e.moneyNet)}</small></span></div>
            <div class="dm-col"><span class="dm-k">Influence</span><span class="dm-v">${reading(e.influenceStock)} <small class="dm-net ${e.influenceNet < 0 ? 'neg' : ''}">${signed(e.influenceNet)}</small></span></div>
            <div class="dm-col"><span class="dm-k">Science/turn</span><span class="dm-v">${signed(e.researchNet)}</span></div>
            <div class="dm-col"><span class="dm-k">Strength (${numText(e.armyCount, '0')})</span><span class="dm-v">${reading(e.combatStrength)}</span></div>
            <div class="dm-col"><span class="dm-k">Stability</span><span class="dm-v">${reading(e.stability, '%')}</span></div>
          </div>

          <div class="dc-live-bar">
            <div class="dc-live-left">${liveHtml}</div>
            <div class="dc-stars-pips" title="Era Stars ${starLabel}">${pips}</div>
          </div>
        </div>
      `;
    }).join('');

    board.querySelectorAll('[data-empcard]').forEach(card => {
      card.onclick = () => focusEmpireAndInspect(parseInt(card.dataset.empcard, 10), true);
    });
    syncDockTopOffset();
  }

  function focusEmpireAndInspect(empIdx, openDynastyPane) {
    const settlements = getActiveSettlements();
    const cap = settlements.find(s => s.empireIndex === empIdx && s.isCapital) || settlements.find(s => s.empireIndex === empIdx);
    if (cap) flyToHex(cap.col, cap.row, 1.8);

    if (openDynastyPane) {
      state.selectedEmp = empIdx;
      state.sigScoreboard = '';
      state.sigDynastyVisuals = '';
      state.sigDynastyOps = '';
      syncDynastySelectButtons();
      switchPane('paneDynasty');
      fetchEmpireBrain(empIdx);
      patchTopHeaderAndScoreboard();
      patchDynastyPane();
    }
  }

  function patchLiveTicker() {
    const calls = (state.dashboard?.recentToolCalls || []).filter(tc => {
      if (state.pinMode === 'core') return toolMeta(tc.toolName).core;
      return true;
    }).slice(0, 16);

    const sig = calls.map(c => c.seq).join(',') + '|' + state.pinMode;
    if (sig === state.sigTicker) return;
    state.sigTicker = sig;

    const el = document.getElementById('liveTickerContainer');
    el.innerHTML = calls.map((tc, idx) => {
      const st = empStyle(tc.empireIndex);
      const m = toolMeta(tc.toolName);
      const parsed = summarizeToolOperation(tc);
      const badge = tc.succeeded ? `<span class="tag-ok">✓</span>` : `<span class="tag-err">✕</span>`;
      const pos = tc.mapX >= 0 ? `(${numText(tc.mapX)},${numText(tc.mapY)})` : '';
      const preview = parsed.chips.map(c => c.text).join(' · ') || parsed.headline;
      return `
        <div class="ticker-item" style="--emp-c:${st.color}" data-tidx="${idx}">
          <div class="ti-row1">
            <span><b>T${numText(tc.turn)}·R${numText(tc.round)}</b> <b style="color:${st.color}">${esc(st.short)}</b> · ${esc(m.label)}</span>
            <span><small style="color:var(--ink-tertiary)">${pos}</small> ${badge}</span>
          </div>
          <div class="ti-row2">${esc(preview)}</div>
        </div>
      `;
    }).join('');

    el.querySelectorAll('[data-tidx]').forEach(node => {
      node.onclick = () => {
        const tc = calls[parseInt(node.dataset.tidx, 10)];
        if (tc && tc.mapX >= 0) {
          flyToHex(tc.mapX, tc.mapY, 1.9);
          openPinDetailModal(tc, 320, window.innerHeight * 0.42);
        }
      };
    });
  }

  function patchOverviewPane() {
    const d = state.dashboard;
    if (!d) return;
    const k = d.kpis;

    const sig = `${k.totalLlmCalls}|${k.totalToolCalls}|${k.totalPromptTokens}|${k.totalTelegrams}|${k.totalFeedbacks}|${d.liveTurn}`;
    if (sig !== state.sigTelemetry) {
      state.sigTelemetry = sig;
      document.getElementById('telemetryGrid').innerHTML = `
        <div class="tel-box"><div class="tel-k">LLM calls</div><div class="tel-v">${Number.isFinite(Number(k.totalLlmCalls)) ? Number(k.totalLlmCalls).toLocaleString('en-US') : numText(k.totalLlmCalls, '0')}</div><div class="tel-s">Avg. ${numText(k.avgLlmLatencySec, '0')}s</div></div>
        <div class="tel-box"><div class="tel-k">Tool success</div><div class="tel-v">${numText(k.toolSuccessRatePct, '0')}%</div><div class="tel-s">Successful ${numText(k.succeededToolCalls, '0')} / ${numText(k.totalToolCalls, '0')}</div></div>
        <div class="tel-box"><div class="tel-k">Input tokens</div><div class="tel-v">${compactNum(k.totalPromptTokens)}</div><div class="tel-s">KV hit rate ${numText(k.cacheHitRatePct, '0')}%</div></div>
        <div class="tel-box"><div class="tel-k">Reasoning tokens</div><div class="tel-v">${compactNum(k.totalReasoningTokens)}</div><div class="tel-s">Total output ${compactNum(k.totalCompletionTokens)}</div></div>
        <div class="tel-box"><div class="tel-k">Turn time</div><div class="tel-v">${numText(k.recentPaceSeconds, '0')}s</div><div class="tel-s">Completed ${numText(k.totalTurnsCompleted, '0')} turns</div></div>
        <div class="tel-box"><div class="tel-k">Verified mail / feedback</div><div class="tel-v">${telegramScopeKey(d) ? numText(k.totalTelegrams, '0') : '—'} / ${numText(k.totalFeedbacks, '0')}</div><div class="tel-s">Gate rejections: ${numText(k.totalGateRejections, '0')}</div></div>
      `;

      const tools = d.toolLeaderboard || [];
      const maxC = tools.length > 0 ? Math.max(1, Number(tools[0].calls) || 1) : 1;
      document.getElementById('toolQuickSummary').textContent = `Active tools: ${tools.length}`;
      document.getElementById('overviewToolBars').innerHTML = tools.slice(0, 10).map(t => {
        const m = toolMeta(t.toolName);
        return `
          <div class="stat-bar-item">
            <div class="sbi-top">
              <span><b>${esc(m.label)}</b> <code style="font-size:10.5px; color:var(--ink-tertiary)">${esc(t.toolName)}</code></span>
              <span><b>${numText(t.calls, '0')}</b> calls · <span style="color:var(--ok)">${numText(t.successRate, '0')}%</span></span>
            </div>
            <div class="sbi-track">
              <div class="sbi-ok" style="width:${pctNum((Number(t.succeeded) / maxC) * 100)}%"></div>
              <div class="sbi-err" style="width:${pctNum((Number(t.failed) / maxC) * 100)}%"></div>
            </div>
          </div>
        `;
      }).join('');
    }
    drawPrecisionChart();
  }

  function formatChartTick(v) {
    const av = Math.abs(v);
    if (av >= 1e6) return (v / 1e6).toFixed(1).replace(/\.0$/, '') + 'M';
    if (av >= 1000) return (v / 1000).toFixed(1).replace(/\.0$/, '') + 'k';
    return Math.round(v).toString();
  }

  function buildSmoothCurveKnots(rawPts, plotWidth) {
    const n = rawPts.length;
    if (n <= 14) return rawPts;
    const targetK = Math.min(28, Math.max(16, Math.round(plotWidth / 15)));
    if (n <= targetK) return rawPts;

    const step = (n - 1) / (targetK - 1);
    const sigma = Math.max(1.25, step * 0.72);
    const inv2Sig2 = 0.5 / (sigma * sigma);
    const winR = Math.ceil(sigma * 2.6);

    const knots = new Array(targetK);
    knots[0] = rawPts[0];
    knots[targetK - 1] = rawPts[n - 1];

    for (let k = 1; k < targetK - 1; k++) {
      const center = k * step;
      const i0 = Math.max(0, Math.floor(center - winR));
      const i1 = Math.min(n - 1, Math.ceil(center + winR));
      let wSum = 0, xSum = 0, ySum = 0;
      for (let i = i0; i <= i1; i++) {
        const d = i - center;
        const w = Math.exp(-(d * d) * inv2Sig2);
        wSum += w;
        xSum += w * rawPts[i].x;
        ySum += w * rawPts[i].y;
      }
      knots[k] = { x: xSum / wSum, y: ySum / wSum };
    }
    return knots;
  }

  // Fritsch-Carlson Monotone Cubic Hermite Spline (exact d3.curveMonotoneX — silky smooth, zero overshoot!)
  function traceMonotoneCubicCurve(ctx, pts) {
    const n = pts.length;
    if (n === 0) return;
    ctx.moveTo(pts[0].x, pts[0].y);
    if (n === 1) return;
    if (n === 2) {
      ctx.lineTo(pts[1].x, pts[1].y);
      return;
    }

    const d = new Array(n - 1);
    const h = new Array(n - 1);
    for (let i = 0; i < n - 1; i++) {
      h[i] = Math.max(1e-6, pts[i + 1].x - pts[i].x);
      d[i] = (pts[i + 1].y - pts[i].y) / h[i];
    }

    const m = new Array(n);
    m[0] = d[0];
    m[n - 1] = d[n - 2];
    for (let i = 1; i < n - 1; i++) {
      m[i] = (d[i - 1] * d[i] <= 0) ? 0 : (d[i - 1] + d[i]) * 0.5;
    }

    for (let i = 0; i < n - 1; i++) {
      if (Math.abs(d[i]) < 1e-9) {
        m[i] = 0;
        m[i + 1] = 0;
      } else {
        const a = m[i] / d[i];
        const b = m[i + 1] / d[i];
        const s2 = a * a + b * b;
        if (s2 > 9) {
          const tau = 3 / Math.sqrt(s2);
          m[i] = tau * a * d[i];
          m[i + 1] = tau * b * d[i];
        }
      }
    }

    for (let i = 0; i < n - 1; i++) {
      const dx = h[i] / 3;
      ctx.bezierCurveTo(
        pts[i].x + dx, pts[i].y + m[i] * dx,
        pts[i + 1].x - dx, pts[i + 1].y - m[i + 1] * dx,
        pts[i + 1].x, pts[i + 1].y
      );
    }
  }

  const METRIC_META = {
    moneyStock:     { label: 'Treasury', unit: ' Money',  signed: false },
    moneyNet:       { label: 'Net income', unit: '/turn', signed: true  },
    scienceNet:     { label: 'Science', unit: '/turn', signed: true  },
    stability:      { label: 'Stability',   unit: '%',   signed: false },
    influenceStock: { label: 'Influence stock', unit: ' Influence', signed: false },
    influenceNet:   { label: 'Net influence', unit: '/turn', signed: true  },
    fame:           { label: 'Fame', unit: '',    signed: false },
    faith:          { label: 'Faith', unit: '/turn', signed: false },
    combatStrength: { label: 'Combat strength', unit: '',    signed: false },
    turnElapsed:    { label: 'Turn duration', unit: 's',   signed: false }
  };

  function getUnifiedChartHistory(metric) {
    if (metric !== 'turnElapsed' && state.analytics?.series?.length > 0) {
      return state.analytics.series.map(pt => ({ turn: pt.t, empires: pt.e }));
    }
    return state.turnHistory.length > 0 ? state.turnHistory : (state.dashboard?.turnHistory || []);
  }

  let chartMeta = null;
  function drawPrecisionChart(force = false) {
    const canvas = document.getElementById('trendChartCanvas');
    const stage = document.getElementById('chartStage');
    if (!canvas || !stage || !state.dashboard) return;
    const rect = stage.getBoundingClientRect();
    if (rect.width < 30 || rect.height < 30) return;

    const m = state.chartMetric;
    const hist = getUnifiedChartHistory(m);
    if (hist.length === 0) return;

    const lastTurnInHist = hist[hist.length - 1]?.turn ?? 0;
    const chartSig = `${m}|${state.chartEmpireScope}|${hist.length}|${lastTurnInHist}|${state.analytics?.readyCount || 0}|${state.chartHoverIdx}|${state.chartLockedTurn}|${state.replayMode ? state.replayTurn : -1}|${Math.round(rect.width)}x${Math.round(rect.height)}|${state.dockWidth}`;
    if (!force && chartSig === state.sigChartRender) return;
    state.sigChartRender = chartSig;

    const W = rect.width, H = rect.height;
    const ctx = prepareHiDpiCanvas(canvas, W, H);

    const padL = 44, padR = 14, padT = 18, padB = 22;
    const pw = W - padL - padR, ph = H - padT - padB;

    const allEmpIds = getActiveEmpireIds();
    const isSingleEmp = state.chartEmpireScope !== 'all' && m !== 'turnElapsed';
    const focusEmpId = isSingleEmp ? parseInt(state.chartEmpireScope, 10) : -1;
    const visibleEmpIds = isSingleEmp ? [focusEmpId] : allEmpIds;

    let minV = (m === 'stability') ? 0 : 0, maxV = (m === 'stability') ? 105 : 10;
    if (m === 'turnElapsed') {
      for (const h of hist) maxV = Math.max(maxV, h.elapsedSec || 0);
    } else {
      minV = Infinity; maxV = -Infinity;
      for (const h of hist) {
        for (const id of visibleEmpIds) {
          const v = h.empires?.[id]?.[m];
          if (!Number.isFinite(v)) continue;
          if (v > maxV) maxV = v;
          if (v < minV) minV = v;
        }
      }
      if (!Number.isFinite(minV)) { minV = 0; maxV = 10; }
      if (minV > 0 && m !== 'stability') minV = 0;
      if (m === 'stability') { minV = Math.max(0, Math.min(minV - 5, 40)); maxV = Math.max(100, maxV + 4); }
      else { maxV = Math.max(minV + 10, maxV * 1.12); }
    }

    // Editorial whisper-light horizontal dashed gridlines + crisp baseline
    ctx.fillStyle = '#71717a';
    ctx.font = '10px "Inter", sans-serif';
    for (let g = 0; g <= 4; g++) {
      const y = padT + (ph * g) / 4;
      const val = maxV - ((maxV - minV) * g) / 4;
      ctx.save();
      if (g < 4) {
        ctx.setLineDash([2.5, 3]);
        ctx.strokeStyle = 'rgba(15, 23, 42, 0.08)';
      } else {
        ctx.strokeStyle = 'rgba(15, 23, 42, 0.16)';
      }
      ctx.lineWidth = 1;
      ctx.beginPath(); ctx.moveTo(padL, y); ctx.lineTo(W - padR, y); ctx.stroke();
      ctx.restore();
      ctx.textAlign = 'right';
      ctx.fillText(formatChartTick(val), padL - 6, y + 3.2);
    }

    const xAt = i => padL + (hist.length === 1 ? pw * 0.5 : (i / (hist.length - 1)) * pw);
    const yAt = v => padT + ph - ((v - minV) / Math.max(1e-6, maxV - minV)) * ph;

    // Build turn -> index lookup for exact turning-point plotting
    const turnToIdx = new Map();
    for (let i = 0; i < hist.length; i++) turnToIdx.set(hist[i].turn, i);

    ctx.textAlign = 'center';
    const xStep = Math.max(1, Math.ceil(hist.length / 6));
    const minCutoff = hist.length - 1 - Math.max(1, Math.ceil(xStep * 0.65));
    for (let i = 0; i <= minCutoff; i += xStep) {
      ctx.fillText(`T${hist[i].turn}`, xAt(i), H - 5);
    }
    ctx.fillText(`T${hist[hist.length - 1].turn}`, xAt(hist.length - 1), H - 5);

    const drawSmoothSeries = (rawPts, strokeColor, rgb, fillTopAlpha, lineWidth = 2.3) => {
      if (rawPts.length === 0) return;
      // Preserve sharper spikes for volatile stocks (moneyStock/influenceStock/stability) while still keeping silky Hermite curves
      const useRaw = (m === 'moneyStock' || m === 'influenceStock' || m === 'stability') && rawPts.length <= 160;
      const curvePts = useRaw ? rawPts : buildSmoothCurveKnots(rawPts, pw * (isSingleEmp ? 1.5 : 1.0));
      const baseY = padT + ph;

      if (curvePts.length >= 2 && fillTopAlpha > 0) {
        const grad = ctx.createLinearGradient(0, padT, 0, baseY);
        grad.addColorStop(0, `rgba(${rgb[0]}, ${rgb[1]}, ${rgb[2]}, ${fillTopAlpha})`);
        grad.addColorStop(1, `rgba(${rgb[0]}, ${rgb[1]}, ${rgb[2]}, 0)`);
        ctx.save();
        ctx.beginPath();
        traceMonotoneCubicCurve(ctx, curvePts);
        ctx.lineTo(curvePts[curvePts.length - 1].x, baseY);
        ctx.lineTo(curvePts[0].x, baseY);
        ctx.closePath();
        ctx.fillStyle = grad;
        ctx.fill();
        ctx.restore();
      }

      ctx.save();
      ctx.lineCap = 'round';
      ctx.lineJoin = 'round';
      ctx.strokeStyle = strokeColor;
      ctx.lineWidth = lineWidth;
      ctx.beginPath();
      traceMonotoneCubicCurve(ctx, curvePts);
      ctx.stroke();
      ctx.restore();

      const endPt = curvePts[curvePts.length - 1];
      ctx.save();
      ctx.beginPath(); ctx.arc(endPt.x, endPt.y, 3.6, 0, Math.PI * 2); ctx.fillStyle = '#ffffff'; ctx.fill();
      ctx.beginPath(); ctx.arc(endPt.x, endPt.y, 2.6, 0, Math.PI * 2); ctx.fillStyle = strokeColor; ctx.fill();
      ctx.restore();
    };

    if (m === 'turnElapsed') {
      const pts = hist.map((h, i) => ({ x: xAt(i), y: yAt(h.elapsedSec || 0) }));
      drawSmoothSeries(pts, '#8c6828', [140, 104, 40], 0.14);
    } else {
      for (const id of visibleEmpIds) {
        const st = empStyle(id);
        for (const pts of metricSegments(hist, id, m, xAt, yAt))
          drawSmoothSeries(pts, st.color, st.rgb, isSingleEmp ? 0.14 : 0.06, isSingleEmp ? 2.6 : 2.15);
      }
    }

    // ---- NUMBERED CAUSAL TURNING-POINT PINS (1..N IN CHRONOLOGICAL ORDER — ZERO OVERLAPPING TEXT!) ----
    state.chartNodeHitboxes = [];
    const inflections = (m !== 'turnElapsed' && state.analytics?.inflections?.[m])
      ? state.analytics.inflections[m].filter(n => !isSingleEmp || n.emp === focusEmpId)
      : [];

    const maxPins = isSingleEmp ? 8 : (state.dockWidth >= 660 ? 10 : 8);
    // Pick top highest-impact turning points, then sort left-to-right by turn so Pin 1..N reads chronologically!
    const chosenPins = inflections
      .slice()
      .sort((a, b) => Math.abs(b.delta) - Math.abs(a.delta))
      .slice(0, maxPins)
      .filter(n => turnToIdx.has(n.t))
      .sort((a, b) => a.t - b.t || a.emp - b.emp);

    const plottedPins = [];
    for (let pi = 0; pi < chosenPins.length; pi++) {
      const nd = chosenPins[pi];
      const hi = turnToIdx.get(nd.t);
      const px = xAt(hi), py = yAt(nd.val);
      const num = pi + 1;
      const isPos = nd.delta >= 0;
      const pinCol = isPos ? '#15803d' : '#dc2626';
      const isLocked = state.chartLockedTurn === nd.t;
      const rPin = isLocked ? 9.5 : 7.6;

      ctx.save();
      if (isLocked) {
        ctx.beginPath(); ctx.arc(px, py, 13, 0, Math.PI * 2);
        ctx.fillStyle = 'rgba(217, 119, 6, 0.22)'; ctx.fill();
      }
      ctx.beginPath(); ctx.arc(px, py, rPin + 1.2, 0, Math.PI * 2);
      ctx.fillStyle = '#ffffff'; ctx.fill();
      ctx.beginPath(); ctx.arc(px, py, rPin, 0, Math.PI * 2);
      ctx.fillStyle = isLocked ? '#d97706' : pinCol; ctx.fill();

      ctx.fillStyle = '#ffffff';
      ctx.font = `800 ${isLocked ? '9.8px' : '8.8px'} "Inter", sans-serif`;
      ctx.textAlign = 'center';
      ctx.textBaseline = 'middle';
      ctx.fillText(String(num), px, py + 0.5);
      ctx.restore();

      const pinObj = { ...nd, num, hi, x: px, y: py };
      plottedPins.push(pinObj);
      state.chartNodeHitboxes.push({ x: px, y: py, r: 12, node: pinObj });
    }

    // Resolve active focus index: hover > locked turning point > replay turn > latest
    let replayChartIdx = -1;
    if (state.replayMode && hist.length > 0) {
      let bestDist = 1e9;
      for (let i = 0; i < hist.length; i++) {
        const dist = Math.abs(hist[i].turn - state.replayTurn);
        if (dist < bestDist) { bestDist = dist; replayChartIdx = i; }
      }
    }
    const lockedIdx = (state.chartLockedTurn > 0 && turnToIdx.has(state.chartLockedTurn)) ? turnToIdx.get(state.chartLockedTurn) : -1;
    const activeIdx = (state.chartHoverIdx >= 0 && state.chartHoverIdx < hist.length)
      ? state.chartHoverIdx
      : (lockedIdx >= 0 ? lockedIdx : (replayChartIdx >= 0 ? replayChartIdx : (hist.length - 1)));
    const hRow = hist[activeIdx];
    const showMarker = (state.chartHoverIdx >= 0 && state.chartHoverIdx < hist.length) || lockedIdx >= 0 || replayChartIdx >= 0;
    const isAmberPlayhead = state.chartHoverIdx < 0 && (lockedIdx >= 0 || replayChartIdx >= 0);

    if (showMarker) {
      const hx = xAt(activeIdx);
      ctx.save();
      if (isAmberPlayhead) {
        ctx.strokeStyle = 'rgba(217, 119, 6, 0.82)';
        ctx.lineWidth = 1.6;
      } else {
        ctx.setLineDash([3, 3]);
        ctx.strokeStyle = 'rgba(15, 23, 42, 0.35)';
        ctx.lineWidth = 1;
      }
      ctx.beginPath(); ctx.moveTo(hx, padT); ctx.lineTo(hx, padT + ph); ctx.stroke();
      ctx.restore();

      if (m === 'turnElapsed') {
        const hy = yAt(hRow.elapsedSec || 0);
        ctx.beginPath(); ctx.arc(hx, hy, 4.2, 0, Math.PI * 2); ctx.fillStyle = '#ffffff'; ctx.fill();
        ctx.beginPath(); ctx.arc(hx, hy, 2.9, 0, Math.PI * 2); ctx.fillStyle = '#8c6828'; ctx.fill();
      } else {
        for (const id of visibleEmpIds) {
          const ep = hRow.empires?.[id];
          if (!Number.isFinite(ep?.[m])) continue;
          const st = empStyle(id);
          const hy = yAt(ep[m]);
          ctx.beginPath(); ctx.arc(hx, hy, 4.4, 0, Math.PI * 2); ctx.fillStyle = '#ffffff'; ctx.fill();
          ctx.beginPath(); ctx.arc(hx, hy, 3.0, 0, Math.PI * 2); ctx.fillStyle = st.color; ctx.fill();
        }
      }
    }

    document.getElementById('crTurnLabel').textContent = `${isAmberPlayhead ? 'Event · ' : ''}Turn ${hRow.turn}`;
    if (m === 'turnElapsed') {
      document.getElementById('crValuesRow').innerHTML = `<span>Total time <b>${numText(hRow.elapsedSec, '0')}s</b> · Input ${compactNum(hRow.promptTokens)} · Reasoning ${compactNum(hRow.reasoningTokens)}</span>`;
    } else {
      const orderedIds = getActiveEmpires().map(e => e.empireIndex).filter(id => visibleEmpIds.includes(id));
      const showIds = orderedIds.length > 0 ? orderedIds : visibleEmpIds;
      document.getElementById('crValuesRow').innerHTML = showIds.map(id => {
        const st = empStyle(id);
        const val = reading(hRow.empires?.[id]?.[m], '', 1);
        return `<span style="color:${st.color}; font-weight:700;"><i class="emp-dot-swatch" style="background:${st.rawHex}"></i>${esc(st.short)} ${val}</span>`;
      }).join('');
    }

    chartMeta = { hist, padL, padR, pw, visibleEmpIds, activeIdx, metric: m };

    // Synchronized Lower Single-Turn Delta Waterfall Strip + Interactive Causal Dossier + 1-to-1 Numbered Receipt List!
    drawDeltaWaterfallChart(hist, m, visibleEmpIds, padL, padR, activeIdx);
    renderCausalDossier(hist, activeIdx, m, visibleEmpIds);
    renderInflectionList(m, plottedPins);
  }

  function drawDeltaWaterfallChart(hist, m, visibleEmpIds, padL, padR, activeIdx) {
    const canvas = document.getElementById('deltaWaterfallCanvas');
    const stage = document.getElementById('waterfallStage');
    if (!canvas || !stage) return;
    if (m === 'turnElapsed' || hist.length < 2) {
      stage.style.display = 'none';
      return;
    }
    stage.style.display = 'block';
    const rect = stage.getBoundingClientRect();
    if (rect.width < 30 || rect.height < 20) return;

    const W = rect.width, H = rect.height;
    const ctx = prepareHiDpiCanvas(canvas, W, H);
    const pw = W - padL - padR;
    const xAt = i => padL + (hist.length === 1 ? pw * 0.5 : (i / (hist.length - 1)) * pw);

    const deltas = new Array(hist.length).fill(0);
    const deltaEmp = new Array(hist.length).fill(-1);
    let maxAbs = 1;
    for (let i = 1; i < hist.length; i++) {
      let bestDelta = 0, bestEmp = visibleEmpIds[0] ?? -1;
      for (const id of visibleEmpIds) {
        const d = metricDelta(hist[i - 1], hist[i], id, m);
        if (d == null) continue;
        if (Math.abs(d) > Math.abs(bestDelta)) { bestDelta = d; bestEmp = id; }
      }
      deltas[i] = bestDelta;
      deltaEmp[i] = bestEmp;
      if (Math.abs(bestDelta) > maxAbs) maxAbs = Math.abs(bestDelta);
    }

    const midY = H * 0.54;
    const halfH = H * 0.38;

    ctx.strokeStyle = 'rgba(15, 23, 42, 0.16)';
    ctx.lineWidth = 1;
    ctx.beginPath(); ctx.moveTo(padL, midY); ctx.lineTo(W - padR, midY); ctx.stroke();

    ctx.fillStyle = '#71717a';
    ctx.font = '9px "Inter", sans-serif';
    ctx.textAlign = 'right';
    ctx.fillText(`+${formatChartTick(maxAbs)}`, padL - 5, 11);
    ctx.fillText(`-${formatChartTick(maxAbs)}`, padL - 5, H - 4);

    const singleEmp = visibleEmpIds.length === 1;
    const barW = Math.max(1.5, Math.min(6, (pw / Math.max(1, hist.length)) * 0.78));
    for (let i = 1; i < hist.length; i++) {
      const d = deltas[i];
      if (Math.abs(d) < 1e-4) continue;
      const x = xAt(i);
      const bh = Math.max(1.2, (Math.abs(d) / maxAbs) * halfH);
      const isAct = i === activeIdx;
      let fillCol;
      if (isAct) {
        fillCol = '#d97706';
      } else if (singleEmp) {
        fillCol = d >= 0 ? 'rgba(21, 128, 61, 0.78)' : 'rgba(220, 38, 38, 0.80)';
      } else {
        const st = empStyle(deltaEmp[i]);
        fillCol = `rgba(${st.rgb[0]}, ${st.rgb[1]}, ${st.rgb[2]}, 0.78)`;
      }
      ctx.fillStyle = fillCol;
      if (d >= 0) ctx.fillRect(x - barW * 0.5, midY - bh, barW, bh);
      else ctx.fillRect(x - barW * 0.5, midY, barW, bh);
    }

    if (activeIdx >= 0 && activeIdx < hist.length) {
      const ax = xAt(activeIdx);
      ctx.strokeStyle = 'rgba(217, 119, 6, 0.8)';
      ctx.lineWidth = 1.25;
      ctx.beginPath(); ctx.moveTo(ax, 0); ctx.lineTo(ax, H); ctx.stroke();
    }

    const wfLbl = document.getElementById('wfCornerLabel');
    if (wfLbl) {
      const mm = METRIC_META[m]?.label || m;
      wfLbl.textContent = singleEmp
        ? `${empStyle(visibleEmpIds[0]).short} · ${mm} per-turn change (green gains, red losses)`
        : `${mm} · Largest change per turn by empire color`
    }
  }

  function renderCausalDossier(hist, activeIdx, m, visibleEmpIds) {
    const box = document.getElementById('chartCausalInspector');
    if (!box || !hist[activeIdx]) return;
    if (m === 'turnElapsed') {
      box.innerHTML = `<div class="cd-empty">Turn time shows model latency and token use across all four seats. Select Treasury, Income, Science, Stability, Influence or Fame to explore the changes.</div>`;
      return;
    }

    const cur = hist[activeIdx];
    const prev = activeIdx > 0 ? hist[activeIdx - 1] : null;
    const t = cur.turn;
    const prevT = prev ? prev.turn : -1;
    const mm = METRIC_META[m] || { label: m, unit: '' };
    const tcMap = state.analytics?.turnCausal || {};

    // Deduplicate causes across exact turn t and action-resolution turn prevT
    const collectBadges = (empId) => {
      const out = [];
      const seen = new Set();
      for (const srcT of [t, prevT]) {
        if (srcT <= 0) continue;
        for (const b of (tcMap[`${srcT}:${empId}`] || [])) {
          if (!seen.has(b.label)) { seen.add(b.label); out.push(b); }
        }
      }
      return out.slice(0, 4);
    };

    const rows = visibleEmpIds.map(id => {
      const diff = metricDelta(prev, cur, id, m);
      const delta = diff == null ? null : Math.round(diff * 10) / 10;
      const pv = reading(prev?.empires?.[id]?.[m], '', 1), cv = reading(cur.empires?.[id]?.[m], '', 1);
      return { id, pv, cv, delta, badges: delta == null ? [] : collectBadges(id) };
    }).sort((a, b) => (b.delta == null ? -1 : Math.abs(b.delta)) - (a.delta == null ? -1 : Math.abs(a.delta)));

    const showRows = visibleEmpIds.length === 1
      ? rows
      : rows.filter((r, idx) => idx < 2 || Math.abs(r.delta) > 0 || r.badges.length > 0).slice(0, 4);

    const rowsHtml = showRows.map(r => {
      const st = empStyle(r.id);
      const dCls = r.delta > 0.05 ? 'pos' : (r.delta < -0.05 ? 'neg' : 'flat');
      const dTxt = r.delta == null ? 'No comparison' : r.delta > 0.05 ? `▲ +${r.delta}${mm.unit}` : (r.delta < -0.05 ? `▼ ${r.delta}${mm.unit}` : 'Unchanged');
      const chipsHtml = r.delta == null ? '' : r.badges.length > 0
        ? r.badges.map(b => `<span class="cause-chip ${esc(b.kind)}" title="${esc(b.detail || b.label)}">${esc(b.label)}</span>`).join('')
        : `<span style="font-size:10.3px; color:var(--ink-tertiary);">Recurring output / Existing districts and trade</span>`;

      return `
        <div class="cd-emp-row" style="--emp-c:${st.rawHex}">
          <div class="cd-emp-head">
            <span><i class="emp-dot-swatch" style="background:${st.rawHex}"></i><span style="color:${st.color}">${esc(st.short)}</span> · ${r.pv} ➔ <b>${r.cv}</b>${mm.unit}</span>
            <span class="cd-delta-pill ${dCls}">${dTxt}</span>
          </div>
          <div class="cd-causes-wrap">${chipsHtml}</div>
        </div>
      `;
    }).join('');

    const lockTxt = state.chartLockedTurn === t ? ' <span style="color:#b45309; font-size:10.2px;">(Locked)</span>' : '';
    box.innerHTML = `
      <div class="cd-top">
        <span class="cd-turn-badge">⏱ Turn ${numText(t)} · ${esc(mm.label)} change breakdown${lockTxt}</span>
        <button class="cd-jump-btn" data-hk-jump="${numText(t, '')}">🗺 View turn map</button>
      </div>
      ${rowsHtml}
    `;
  }

  function renderInflectionList(m, plottedPins) {
    const listBox = document.getElementById('causalInflectionList');
    const titleEl = document.getElementById('inflectionListTitle');
    if (!listBox) return;

    const mm = METRIC_META[m] || { label: m, unit: '' };
    if (titleEl) titleEl.textContent = `${mm.label} · Events numbered to match the chart (${plottedPins?.length || 0})`;

    if (m === 'turnElapsed' || !plottedPins || plottedPins.length === 0) {
      listBox.innerHTML = `<div class="cd-empty">${state.analytics?.indexing ? 'Indexing events across the match…' : 'No major changes for this metric'}</div>`;
      return;
    }

    listBox.innerHTML = plottedPins.map(n => {
      const st = empStyle(n.emp);
      const isPos = n.delta >= 0;
      const dCls = isPos ? 'pos' : 'neg';
      const dStr = `${isPos ? '+' : ''}${numText(n.delta)}${esc(mm.unit)}`;
      const causeChips = (n.causes && n.causes.length > 0)
        ? n.causes.map(c => `<span class="cause-chip ${esc(c.kind)}" style="padding:0.5px 5px; font-size:10px;">${esc(c.label)}</span>`).join(' ')
        : `<span style="color:var(--ink-tertiary); font-size:10.2px;">${isPos ? 'Output increase / Net settlement' : 'Resource use or upkeep this turn'}</span>`;
      const isAct = state.chartLockedTurn === n.t;
      return `
        <div class="inflection-row ${isAct ? 'active' : ''}" style="--emp-c:${st.rawHex}" data-infturn="${numText(n.t, '')}" data-infemp="${numText(n.emp, '')}">
          <span class="pin-num-badge ${dCls}">${numText(n.num)}</span>
          <div class="ir-left">
            <div class="ir-head">
              <span class="ir-turn">T${numText(n.t)}</span>
              <span style="color:${st.color}">${esc(st.short)}</span>
              <span style="color:var(--ink-tertiary); font-weight:600; font-size:10.2px;">${numText(n.prev)} ➔ ${numText(n.val)}${esc(mm.unit)}</span>
            </div>
            <div class="ir-causes">${causeChips}</div>
          </div>
          <div class="ir-right">
            <span class="cd-delta-pill ${dCls}">${dStr}</span>
            <button class="cd-jump-btn" style="padding:1px 5px; font-size:9.8px;" data-hk-jump="${numText(n.t, '')}" data-hk-stop="1">🗺 Map</button>
          </div>
        </div>
      `;
    }).join('');

    listBox.querySelectorAll('[data-infturn]').forEach(row => {
      row.onclick = () => {
        const t = parseInt(row.dataset.infturn, 10);
        state.chartLockedTurn = (state.chartLockedTurn === t) ? -1 : t;
        drawPrecisionChart();
      };
    });
  }

  const trendCanvas = document.getElementById('trendChartCanvas');
  const waterfallCanvas = document.getElementById('deltaWaterfallCanvas');
  trendCanvas.style.cursor = 'pointer';
  if (waterfallCanvas) waterfallCanvas.style.cursor = 'pointer';

  function bindChartHoverAndClick(cvs) {
    if (!cvs) return;
    cvs.addEventListener('mousemove', e => {
      if (!chartMeta || chartMeta.hist.length === 0) return;
      const rect = cvs.getBoundingClientRect();
      const rel = Math.max(0, Math.min(1, (e.clientX - rect.left - chartMeta.padL) / Math.max(1, chartMeta.pw)));
      const nextIdx = Math.round(rel * (chartMeta.hist.length - 1));
      if (nextIdx !== state.chartHoverIdx) {
        state.chartHoverIdx = nextIdx;
        drawPrecisionChart();
      }
    });
    cvs.addEventListener('mouseleave', () => {
      if (state.chartHoverIdx !== -1) {
        state.chartHoverIdx = -1;
        drawPrecisionChart();
      }
    });
    cvs.addEventListener('click', e => {
      if (!chartMeta || chartMeta.hist.length === 0) return;
      const rect = cvs.getBoundingClientRect();
      const mx = e.clientX - rect.left, my = e.clientY - rect.top;
      if (cvs === trendCanvas && state.chartNodeHitboxes.length > 0) {
        let best = null, bestD = 121;
        for (const hb of state.chartNodeHitboxes) {
          const d2 = (hb.x - mx) ** 2 + (hb.y - my) ** 2;
          if (d2 < bestD) { bestD = d2; best = hb; }
        }
        if (best) {
          state.chartLockedTurn = best.node.t;
          drawPrecisionChart();
          return;
        }
      }
      const rel = Math.max(0, Math.min(1, (mx - chartMeta.padL) / Math.max(1, chartMeta.pw)));
      const idx = Math.round(rel * (chartMeta.hist.length - 1));
      const clickedTurn = chartMeta.hist[idx]?.turn;
      if (clickedTurn > 0) {
        state.chartLockedTurn = clickedTurn;
        drawPrecisionChart();
      }
    });
  }
  bindChartHoverAndClick(trendCanvas);
  bindChartHoverAndClick(waterfallCanvas);

  // ==================== PANE 2: VISUAL CITIES / BUILDS + STRUCTURED OPS + FORMATTED BRAIN ====================
  function patchDynastyPane() {
    if (!state.dashboard) return;
    const emp = state.selectedEmp;
    const st = empStyle(emp);

    // 1. Visual Cities, Live Construction Progress Bars, Active Tech & Era Stars
    const detail = state.dashboard.worldEntities?.empireDetails?.[emp];
    const visSig = JSON.stringify(detail || emp);
    if (visSig !== state.sigDynastyVisuals) {
      state.sigDynastyVisuals = visSig;
      const box = document.getElementById('dynastyCitiesVisualList');
      if (!detail) {
        box.innerHTML = `<div style="font-size:11.5px; color:var(--ink-tertiary)">No live city queue snapshot</div>`;
      } else {
        const citiesHtml = (detail.settlements || []).map(s => {
          const isCity = s.status === 'City';
          const modeTag = s.scienceMode ? '<span class="fims-chip fc-sci">Collective Minds (Industry to Science)</span>'
                        : (s.industryMode ? '<span class="fims-chip fc-ind">Land Raiser (Science to Industry)</span>' : '');
          const q = s.queue || [];
          let buildHtml = '';
          if (q.length > 0) {
            const top = q[0];
            const xyStr = top.targetCol >= 0 ? ` @(${numText(top.targetCol)},${numText(top.targetRow)})` : ' (Infrastructure/unit)';
            const flyCol = numText(top.targetCol >= 0 ? top.targetCol : s.col, '');
            const flyRow = numText(top.targetRow >= 0 ? top.targetRow : s.row, '');
            const restPills = q.slice(1, 5).map(item => {
              const cCol = numText(item.targetCol >= 0 ? item.targetCol : s.col, '');
              const cRow = numText(item.targetRow >= 0 ? item.targetRow : s.row, '');
              const loc = item.targetCol >= 0 ? `@(${numText(item.targetCol)},${numText(item.targetRow)})` : '';
              return `<span class="q-pill" data-hk-fly="${cCol},${cRow}">#${numText((item.queueIndex ?? 0) + 1)} ${esc(item.name)}${loc}</span>`;
            }).join('<span style="color:var(--ink-tertiary)">➔</span>');

            buildHtml = `
              <div class="build-progress-box" data-hk-fly="${flyCol},${flyRow}">
                <div class="bpb-row">
                  <span><b style="color:var(--accent-gold)">🔨 Building: ${esc(top.name)}</b><small style="color:var(--ink-secondary)">${xyStr}</small></span>
                  <span><b>${numText(top.invested, '0')}/${numText(top.cost, '0')}</b> (${numText(top.pct, '0')}% · Turns left: ${numText(top.turns)})</span>
                </div>
                <div class="bpb-bar"><div class="bpb-fill" style="width:${pctNum(top.pct)}%"></div></div>
              </div>
              ${restPills ? `<div class="queue-flow-row"><span style="color:var(--ink-tertiary)">Up next:</span>${restPills}</div>` : ''}
            `;
          } else if (isCity) {
            buildHtml = `<div style="font-size:11px; color:var(--ink-tertiary);">Queue empty</div>`;
          }

          return `
            <div class="city-visual-card" style="--emp-c:${st.color}">
              <div class="cvc-top">
                <span class="cvc-name" data-hk-fly="${numText(s.col, '')},${numText(s.row, '')}">${s.isCapital ? '★ ' : (isCity ? '🏛 ' : '▲ ')}${esc(s.name)} <small style="font-weight:600; color:var(--ink-secondary)">(${isCity ? `Population ${numText(s.population)}/${numText(s.populationLimit)}` : 'Outpost'} · 📍${numText(s.col)},${numText(s.row)})</small></span>
                ${modeTag}
              </div>
              ${isCity ? `
                <div class="fims-chip-row">
                  <span class="fims-chip fc-food">Net Food ${signedDec(s.growthNet)}</span>
                  <span class="fims-chip fc-ind">Industry +${numText(s.industryNet, '0')}</span>
                  <span class="fims-chip fc-mon">Money ${signedDec(s.moneyNet)}</span>
                  <span class="fims-chip fc-sci">Science +${numText(s.scienceNet, '0')}</span>
                  <span class="fims-chip fc-stab">Stability ${reading(s.stability, '%')}</span>
                </div>
              ` : ''}
              ${buildHtml}
            </div>
          `;
        }).join('');

        // Tech queue progress bar
        const tq = detail.techQueue || [];
        let techHtml = '';
        if (tq.length > 0) {
          const t0 = tq[0];
          const nextTechs = tq.slice(1, 5).map(t => `<span class="q-pill" style="cursor:default">${esc(t.name)}</span>`).join('<span style="color:var(--ink-tertiary)">➔</span>');
          techHtml = `
            <div class="build-progress-box" style="border-color:rgba(2,132,199,0.35); cursor:default;">
              <div class="bpb-row">
                <span><b style="color:#0369a1">🔬 Researching: ${esc(t0.name)}</b> <small style="color:var(--ink-tertiary)">(Completed: ${numText(detail.completedTechs, '0')})</small></span>
                <span><b>${numText(t0.invested, '0')}/${numText(t0.cost, '0')}</b> (${numText(t0.pct, '0')}% · Turns left: ${numText(t0.turns)})</span>
              </div>
              <div class="bpb-bar"><div class="bpb-fill sci" style="width:${pctNum(t0.pct)}%"></div></div>
              ${nextTechs ? `<div class="queue-flow-row" style="margin-top:2px;"><span style="color:var(--ink-tertiary)">Up next:</span>${nextTechs}</div>` : ''}
            </div>
          `;
        }

        // Era Stars 7-grid
        const stars = detail.eraStars || [];
        const starsHtml = stars.length > 0 ? `
          <div class="erastars-mini-grid">
            ${stars.map(es => {
              const starStr = Number.isInteger(es.level) && es.level >= 0 && es.level <= es.maxLevel && es.maxLevel > 0 && es.maxLevel <= 32
                ? '★'.repeat(es.level) + '☆'.repeat(es.maxLevel - es.level)
                : `${numText(es.level)}/${numText(es.maxLevel)}`;
              const affinityLabel = AFFINITY_LABELS[es.orientation] || es.orientation;
              return `
                <div class="es-mini-cell">
                  <div style="display:flex; justify-content:space-between;">
                    <span><b>${esc(affinityLabel)} Stars</b> <span style="color:var(--accent-brass)">${starStr}</span></span>
                    <span style="color:var(--ink-secondary)">${es.maxed ? 'Max tier' : numText(es.score) + '/' + numText(es.threshold)}</span>
                  </div>
                  ${Number.isFinite(es.pct) ? `<div class="bpb-bar" style="height:3.5px;"><div class="bpb-fill" style="width:${pctNum(es.pct)}%"></div></div>` : ''}
                </div>
              `;
            }).join('')}
          </div>
        ` : '';

        box.innerHTML = citiesHtml + techHtml + starsHtml;
      }
    }

    // 2. Structured Visual Operation Cards (Zero Raw JSON!)
    const ops = (state.dashboard.recentToolCalls || []).filter(tc => {
      if (tc.empireIndex !== emp) return false;
      if (state.empOpFilter === 'ok' && !tc.succeeded) return false;
      if (state.empOpFilter === 'err' && tc.succeeded) return false;
      return true;
    });

    const sig = `${emp}|${state.empOpFilter}|${ops.map(o => o.seq).join(',')}`;
    if (sig !== state.sigDynastyOps) {
      state.sigDynastyOps = sig;
      document.getElementById('dynastyOpsTitle').innerHTML = `<span style="color:${st.color}">${esc(st.short)} (E${emp})</span> Action log (${ops.length})`;
      const box = document.getElementById('dynastyOpsContainer');
      box.innerHTML = ops.length === 0
        ? `<div style="font-size:12px; color:var(--ink-tertiary);">No actions match these filters</div>`
        : ops.map((tc, i) => renderVisualOperationCardHtml(tc, i, false)).join('');

      box.querySelectorAll('[data-opidx]').forEach(el => {
        el.onclick = () => {
          const tc = ops[parseInt(el.dataset.opidx, 10)];
          if (tc && tc.mapX >= 0) {
            flyToHex(tc.mapX, tc.mapY, 1.9);
            openPinDetailModal(tc, 80, 180);
          }
        };
      });
    }

    if (!state.brainData[emp]) fetchEmpireBrain(emp);
    else patchBrainReader();
  }

  function patchBrainReader() {
    const b = state.brainData[state.selectedEmp];
    if (!b) return;
    const mem = b.memory || {};
    document.getElementById('brainCallBadge').textContent = b.latestCallLabel || '';

    let text = '';
    switch (state.brainTab) {
      case 'strategy': text = mem.GrandStrategyAndEraPlan || ''; break;
      case 'city':     text = mem.CityAndEconomyPlan || ''; break;
      case 'tech':     text = mem.ResearchSocietyAndReligionPlan || ''; break;
      case 'diplo':    text = mem.DiplomacyAndMilitaryLedger || ''; break;
      case 'chronicle': {
        const pins = (mem.PinnedMilestones || []).map(x => typeof x === 'string' ? x : JSON.stringify(x)).join('\n');
        const ch = (mem.TurnChronicle || []).slice(-12).reverse().map(x => typeof x === 'string' ? x : JSON.stringify(x)).join('\n');
        text = `PINNED MILESTONES:\n${pins}\n\nRECENT TURN CHRONICLE:\n${ch}`;
        break;
      }
      case 'cot':
        text = b.latestReasoning ? `LATEST REASONING (${b.latestCallLabel}):\n${b.latestReasoning}` : (b.latestResponse || '');
        break;
    }

    const sig = `${state.selectedEmp}|${state.brainTab}|${text.length}|${text.slice(0, 80)}`;
    if (sig !== state.sigBrain) {
      state.sigBrain = sig;
      document.getElementById('notebookReader').innerHTML = formatStrategicDocHtml(text);
    }
  }

  // ==================== PANE 2: REDESIGNED INSTITUTIONAL STUDIO (RELIGION STORY, CIVICS MATRIX & ERA LINEAGE) ====================
  function patchInstitutionsPane(force = false) {
    document.querySelectorAll('#paneInstitutions .inst-section').forEach(sec => {
      const show = state.instSubTab === 'all' || sec.dataset.inst === state.instSubTab;
      sec.classList.toggle('hidden', !show);
    });

    if (!state.analytics) {
      fetchAnalytics(true);
      return;
    }

    const instSig = `${state.instSubTab}|${state.analytics.readyCount}|${state.analytics.maxTurn}|${state.analytics.wonders?.length || 0}|${state.dockWidth}`;
    if (!force && instSig === state.sigInstitutions) return;
    state.sigInstitutions = instSig;

    if (state.instSubTab === 'all' || state.instSubTab === 'religion') {
      drawReligionStreamgraph();
      renderReligionCards();
    }
    if (state.instSubTab === 'all' || state.instSubTab === 'civics') {
      renderCivicsMatrix();
    }
    if (state.instSubTab === 'all' || state.instSubTab === 'wonders') {
      renderEraLineageAndWonders();
    }
  }

  function getReligionColor(rel) {
    if (rel.isAnimist) return { hex: '#94a887', rgb: [148, 168, 135], ink: '#465c3a' };
    if (rel.isAtheism) return { hex: '#475569', rgb: [71, 85, 105], ink: '#1e293b' };
    if (rel.founderEmpireIndex >= 0) {
      const st = empStyle(rel.founderEmpireIndex);
      return { hex: st.rawHex, rgb: st.rgb, ink: st.color };
    }
    return { hex: '#a8a29e', rgb: [168, 162, 158], ink: '#57534e' };
  }

  function drawReligionStreamgraph() {
    const canvas = document.getElementById('religionStreamCanvas');
    const stage = document.getElementById('religionStreamStage');
    if (!canvas || !stage || !state.analytics?.religions) return;
    const rect = stage.getBoundingClientRect();
    if (rect.width < 40 || rect.height < 40) return;

    const W = rect.width, H = rect.height;
    const ctx = prepareHiDpiCanvas(canvas, W, H);

    const rels = (state.analytics.religions || []).filter(r => (r.history || []).length > 0);
    if (rels.length === 0) return;

    // Order bands cleanly: Animism bottom -> founded faiths -> State Atheism top so visual story reads left-to-right!
    const orderedRels = rels.slice().sort((a, b) => {
      const rank = r => r.isAnimist ? 0 : (r.isAtheism ? 99 : (10 + (r.founderEmpireIndex >= 0 ? r.founderEmpireIndex : 5)));
      return rank(a) - rank(b);
    });

    const minT = Math.max(1, state.analytics.minTurn || 1);
    const maxT = Math.max(minT + 1, state.analytics.maxTurn || 100);
    const turnSet = new Set([minT, maxT]);
    for (const r of orderedRels) for (const pt of r.history) turnSet.add(pt[0]);
    const turns = Array.from(turnSet).sort((a, b) => a - b);
    if (turns.length < 2) return;

    const valMatrix = orderedRels.map(r => {
      const h = r.history;
      let hi = 0;
      return turns.map(t => {
        while (hi + 1 < h.length && h[hi + 1][0] <= t) hi++;
        return h[hi][0] <= t ? h[hi][1] : 0;
      });
    });

    const totals = turns.map((_, ti) => valMatrix.reduce((acc, row) => acc + row[ti], 0));
    const maxTotal = Math.max(10, ...totals) * 1.18;

    const padL = 38, padR = 14, padT = 24, padB = 22;
    const pw = W - padL - padR, ph = H - padT - padB;
    const xOfTurn = t => padL + ((t - minT) / Math.max(1, maxT - minT)) * pw;
    const yAt = v => padT + ph - (v / maxTotal) * ph;

    // Horizontal gridlines
    ctx.font = '9.5px "Inter", sans-serif';
    ctx.fillStyle = '#71717a';
    for (let g = 0; g <= 3; g++) {
      const y = padT + (ph * g) / 3;
      const v = Math.round(maxTotal * (1 - g / 3));
      ctx.save();
      ctx.setLineDash([2, 3]);
      ctx.strokeStyle = 'rgba(15, 23, 42, 0.08)';
      ctx.beginPath(); ctx.moveTo(padL, y); ctx.lineTo(W - padR, y); ctx.stroke();
      ctx.restore();
      ctx.textAlign = 'right';
      ctx.fillText(`${v}`, padL - 5, y + 3);
    }

    // Stacked area polygons + smart peak/tail inline labels!
    const cumBottom = new Array(turns.length).fill(0);
    for (let ri = 0; ri < orderedRels.length; ri++) {
      const rel = orderedRels[ri];
      const col = getReligionColor(rel);
      const topPts = turns.map((t, ti) => ({ x: xOfTurn(t), y: yAt(cumBottom[ti] + valMatrix[ri][ti]) }));
      const botPts = turns.map((t, ti) => ({ x: xOfTurn(t), y: yAt(cumBottom[ti]) }));

      ctx.save();
      ctx.beginPath();
      ctx.moveTo(topPts[0].x, topPts[0].y);
      for (let ti = 1; ti < topPts.length; ti++) ctx.lineTo(topPts[ti].x, topPts[ti].y);
      for (let ti = botPts.length - 1; ti >= 0; ti--) ctx.lineTo(botPts[ti].x, botPts[ti].y);
      ctx.closePath();
      ctx.fillStyle = `rgba(${col.rgb[0]}, ${col.rgb[1]}, ${col.rgb[2]}, ${rel.isAnimist ? 0.36 : 0.48})`;
      ctx.fill();

      ctx.strokeStyle = col.ink;
      ctx.lineWidth = 1.5;
      ctx.beginPath();
      ctx.moveTo(topPts[0].x, topPts[0].y);
      for (let ti = 1; ti < topPts.length; ti++) ctx.lineTo(topPts[ti].x, topPts[ti].y);
      ctx.stroke();
      ctx.restore();

      // Label each significant band at its thickest point (so even Animism T80 and dissolved Ming Faith T240 are clearly named!)
      let peakTi = 0, peakVal = 0;
      for (let ti = 0; ti < turns.length; ti++) {
        if (valMatrix[ri][ti] > peakVal) { peakVal = valMatrix[ri][ti]; peakTi = ti; }
      }
      if (peakVal >= maxTotal * 0.11) {
        const lastVal = valMatrix[ri][turns.length - 1];
        const useEnd = lastVal >= maxTotal * 0.14;
        const tiLabel = useEnd ? turns.length - 1 : peakTi;
        const lx = useEnd ? (W - padR - 4) : Math.max(padL + 36, Math.min(W - padR - 36, topPts[tiLabel].x));
        const ly = (topPts[tiLabel].y + botPts[tiLabel].y) * 0.5;
        const cleanNm = rel.name.replace(/\s*\((?:dissolved|\u5df2\u6d88\u6563)\)/, '');
        const lbl = useEnd ? `${cleanNm} ${lastVal} followers` : `${cleanNm} (peak ${peakVal})`;

        ctx.save();
        ctx.font = '700 9.8px "Inter", "PingFang SC", sans-serif';
        ctx.textAlign = useEnd ? 'right' : 'center';
        ctx.textBaseline = 'middle';
        ctx.strokeStyle = 'rgba(255,255,255,0.92)';
        ctx.lineWidth = 3;
        ctx.strokeText(lbl, lx, ly);
        ctx.fillStyle = col.ink;
        ctx.fillText(lbl, lx, ly);
        ctx.restore();
      }

      for (let ti = 0; ti < turns.length; ti++) cumBottom[ti] += valMatrix[ri][ti];
    }

    // Key Religious Plot-Twist Annotations (e.g. T255 Ming -> State Atheism!)
    const annots = (state.analytics.religionAnnotations || []).filter(a => a.t >= minT && a.t <= maxT);
    const usedAnnX = [];
    for (const a of annots.slice().reverse()) {
      const ax = xOfTurn(a.t);
      if (usedAnnX.some(ux => Math.abs(ux - ax) < 72)) continue;
      usedAnnX.push(ax);
      ctx.save();
      ctx.setLineDash([3, 2.5]);
      ctx.strokeStyle = 'rgba(180, 83, 9, 0.55)';
      ctx.lineWidth = 1.1;
      ctx.beginPath(); ctx.moveTo(ax, padT - 4); ctx.lineTo(ax, padT + ph); ctx.stroke();
      ctx.setLineDash([]);

      const tag = `T${a.t} ${a.label}`;
      ctx.font = '700 9.2px "Inter", "PingFang SC", sans-serif';
      const tw = ctx.measureText(tag).width + 8;
      const bx = Math.max(padL, Math.min(W - padR - tw, ax - tw * 0.5));
      roundRect(ctx, bx, 3, tw, 15, 3.5);
      ctx.fillStyle = '#fffbeb'; ctx.fill();
      ctx.strokeStyle = '#d97706'; ctx.lineWidth = 0.9; ctx.stroke();
      ctx.fillStyle = '#92400e';
      ctx.textAlign = 'center'; ctx.textBaseline = 'middle';
      ctx.fillText(tag, bx + tw * 0.5, 10.7);
      ctx.restore();
    }

    // X-axis turns
    ctx.textAlign = 'center';
    ctx.fillStyle = '#71717a';
    ctx.font = '9.5px "Inter", sans-serif';
    for (let k = 0; k <= 4; k++) {
      const tv = Math.round(minT + ((maxT - minT) * k) / 4);
      ctx.fillText(`T${tv}`, xOfTurn(tv), H - 5);
    }
  }

  function renderReligionCards() {
    const box = document.getElementById('religionCardsList');
    if (!box || !state.analytics?.religions) return;
    const rels = (state.analytics.religions || []).filter(r => !r.isAnimist || r.followers > 0);
    const totalFollowers = Math.max(1, rels.reduce((acc, r) => acc + (r.followers || 0), 0));

    box.innerHTML = rels.map(r => {
      const col = getReligionColor(r);
      const sharePct = Math.round(((r.followers || 0) / totalFollowers) * 100);
      const adoptersHtml = (r.adopters || []).length > 0
        ? r.adopters.map(id => {
            const st = empStyle(id);
            return `<span class="v-chip" style="border-color:${st.rawHex}; color:${st.color};">State religion of ${esc(st.short)}</span>`;
          }).join('')
        : `<span style="font-size:10px; color:var(--ink-tertiary);">${r.dissolved ? 'Former state religion (replaced by State Atheism)' : 'No empire has adopted this faith'}</span>`;

      const tenetsHtml = (r.tenets || []).length > 0
        ? r.tenets.map(tn => `<span class="tenet-pill">${esc(tn.label)}${tn.turn > 0 ? `<small>T${numText(tn.turn)}</small>` : ''}</span>`).join('')
        : `<span style="font-size:10.4px; color:var(--ink-tertiary);">Peak ${numText(r.peakFollowers, '0')} followers · Remaining Holy Sites ${numText(r.holySites, '0')}</span>`;

      return `
        <div class="rel-card ${r.dissolved ? 'dissolved' : ''}" style="--rel-c:${col.hex}">
          <div class="rel-card-head">
            <span style="font-weight:800; font-size:12px; color:${col.ink};">${r.isAtheism ? '⚛ ' : '✦ '}${esc(r.name)}</span>
            <span style="font-size:10.6px; font-weight:700; color:var(--ink-secondary);">
              Current <b>${numText(r.followers, '0')}</b> followers (${pctNum(sharePct)}%) · Peak ${numText(r.peakFollowers, '0')} · Holy Sites ${numText(r.holySites, '0')}
            </span>
          </div>
          <div class="rel-share-bar"><div class="rel-share-fill" style="width:${pctNum(sharePct)}%; background:${col.hex};"></div></div>
          <div style="display:flex; flex-wrap:wrap; gap:4px; align-items:center;">${adoptersHtml}</div>
          <div class="tenet-ladder">${tenetsHtml}</div>
        </div>
      `;
    }).join('');
  }

  function renderCivicsMatrix() {
    const ideoStrip = document.getElementById('ideologySummaryStrip');
    const wrap = document.getElementById('civicsMatrixWrap');
    if (!wrap || !state.analytics) return;

    const empIds = getActiveEmpireIds();
    const ideoSum = state.analytics.ideologySummary || [];
    if (ideoStrip) {
      ideoStrip.innerHTML = ideoSum.map(item => {
        const st = empStyle(item.empireIndex);
        const tags = (item.axes || []).map(a => {
          const valStr = a.value > 0 ? `+${numText(a.value)}` : numText(a.value);
          return `<span class="ideo-tag">${esc(a.orientation)} ${valStr}</span>`;
        }).join('');
        return `
          <div class="ideo-emp-card" style="--emp-c:${st.rawHex}">
            <div style="display:flex; justify-content:space-between; font-weight:800;">
              <span style="color:${st.color}">${esc(st.short)}</span>
              <span style="color:var(--ink-tertiary); font-weight:600;">${numText(item.enactedCount, '0')} civics</span>
            </div>
            <div class="ideo-axis-tags">${tags}</div>
          </div>
        `;
      }).join('');
    }

    const rows = state.analytics.civicsMatrix || [];
    if (rows.length === 0) {
      wrap.innerHTML = `<div class="cd-empty" style="padding:10px;">No enacted civics recorded</div>`;
      return;
    }

    const headCols = empIds.map(id => {
      const st = empStyle(id);
      return `<th><i class="emp-dot-swatch" style="background:${st.rawHex}"></i><span style="color:${st.color}">${esc(st.short)}</span></th>`;
    }).join('');

    const bodyRows = rows.map(r => {
      const cells = empIds.map(id => {
        const c = r.choices?.[id];
        if (!c) return `<td><span class="cm-none">—</span></td>`;
        const tTag = c.t > 0 ? `<span class="cm-turn">T${numText(c.t)}</span>` : '';
        return `<td><span class="cm-choice">${esc(c.choice)}</span>${tTag}</td>`;
      }).join('');
      return `<tr><td class="cm-topic">${esc(r.topic)}</td>${cells}</tr>`;
    }).join('');

    wrap.innerHTML = `
      <table class="civics-matrix-table">
        <thead><tr><th class="cm-topic">Civic</th>${headCols}</tr></thead>
        <tbody>${bodyRows}</tbody>
      </table>
    `;
  }

  function renderEraLineageAndWonders() {
    const linBox = document.getElementById('eraLineageList');
    if (linBox && state.analytics?.eraLineage) {
      linBox.innerHTML = state.analytics.eraLineage.map(el => {
        const st = empStyle(el.empireIndex);
        const stepsHtml = (el.steps || []).map(s => {
          const aff = AFFINITY_LABELS[s.affinity] || '';
          return `<span class="era-step-chip"><small>T${numText(s.t)}·E${numText(s.era)}</small>${esc(s.name)}${aff ? ` (${esc(aff)})` : ''}</span>`;
        }).join('<span style="color:var(--ink-tertiary); font-size:10px;">➔</span>');
        return `
          <div class="era-lineage-row" style="--emp-c:${st.rawHex}">
            <div style="font-size:11px; font-weight:800; color:${st.color};">E${numText(el.empireIndex)} ${esc(st.short)}</div>
            <div class="era-steps-rail">${stepsHtml}</div>
          </div>
        `;
      }).join('');
    }

    const box = document.getElementById('wondersShowcaseList');
    const badge = document.getElementById('wondersCountBadge');
    if (!box || !state.analytics?.wonders) return;
    const wonders = state.analytics.wonders || [];
    if (badge) badge.textContent = `Wonders: ${wonders.length}`;
    if (wonders.length === 0) {
      box.innerHTML = `<div class="cd-empty">No empire has claimed a World Wonder</div>`;
      return;
    }
    box.innerHTML = wonders.map(w => {
      const st = w.empireIndex >= 0 ? empStyle(w.empireIndex) : { short: 'Unknown', rawHex: '#c9921a', color: '#854d0e' };
      const statusNorm = (w.status || '').toLowerCase();
      const isBuilt = statusNorm === 'built';
      const statusLabel = isBuilt ? 'Built' : (statusNorm === 'claimed' ? 'Claimed' : 'In progress');
      return `
        <div class="wonder-card" style="--emp-c:${st.rawHex}">
          <div style="display:flex; justify-content:space-between; gap:4px; align-items:center;">
            <b style="color:var(--ink-strong);">${esc(w.name)}</b>
            <span class="${isBuilt ? 'tag-ok' : 'v-chip'}">${statusLabel}</span>
          </div>
          <div style="font-size:10.4px; color:var(--ink-secondary);">
            <i class="emp-dot-swatch" style="background:${st.rawHex}"></i><b style="color:${st.color}">${esc(st.short)}</b> · Era ${numText(w.era)} · +${numText(w.fame, '0')} Fame
          </div>
        </div>
      `;
    }).join('');
  }

  // ==================== PANE 4: REDESIGNED DIPLOMACY GANTT RIBBONS, TRADE MATRIX & TELEGRAMS ====================
  const DIPLO_SPAN_COLORS = {
    Unknown:       '#e2e8f0',
    Peace:         '#94a3b8',
    NonAggression: '#14b8a6',
    Alliance:      '#22c55e',
    War:           '#dc2626'
  };

  function drawDiplomacyGantt() {
    const canvas = document.getElementById('diploGanttCanvas');
    const stage = document.getElementById('diploGanttStage');
    if (!canvas || !stage || !state.analytics?.diplomacyPairs) return;
    const rect = stage.getBoundingClientRect();
    if (rect.width < 40 || rect.height < 40) return;

    const W = rect.width, H = rect.height;
    const ctx = prepareHiDpiCanvas(canvas, W, H);

    const pairs = state.analytics.diplomacyPairs || [];
    if (pairs.length === 0) return;

    const minT = Math.max(1, state.analytics.minTurn || 1);
    const maxT = Math.max(minT + 1, state.analytics.maxTurn || state.dashboard?.liveTurn || 100);
    const padL = 94, padR = 14, padT = 12, padB = 22;
    const pw = W - padL - padR, ph = H - padT - padB;
    const xOfTurn = t => padL + ((t - minT) / Math.max(1, maxT - minT)) * pw;
    const rowH = ph / pairs.length;

    // Index telegram turns per bilateral pair for vertical tick bursts!
    const tgByPair = new Map();
    const allTelegrams = currentTelegrams();
    for (const tg of allTelegrams) {
      if (tg.recipientEmpireIndex < 0 || tg.senderEmpireIndex === tg.recipientEmpireIndex) continue;
      const pk = `${Math.min(tg.senderEmpireIndex, tg.recipientEmpireIndex)}-${Math.max(tg.senderEmpireIndex, tg.recipientEmpireIndex)}`;
      if (!tgByPair.has(pk)) tgByPair.set(pk, []);
      tgByPair.get(pk).push(tg.turn);
    }

    // Background turn ticks
    ctx.font = '9.2px "Inter", sans-serif';
    ctx.fillStyle = '#71717a';
    ctx.textAlign = 'center';
    for (let k = 0; k <= 5; k++) {
      const tv = Math.round(minT + ((maxT - minT) * k) / 5);
      const x = xOfTurn(tv);
      ctx.save();
      ctx.setLineDash([2, 3]);
      ctx.strokeStyle = 'rgba(15, 23, 42, 0.08)';
      ctx.beginPath(); ctx.moveTo(x, padT); ctx.lineTo(x, H - padB); ctx.stroke();
      ctx.restore();
      ctx.fillText(`T${tv}`, x, H - 6);
    }

    state.diploRowHitboxes = [];
    pairs.forEach((p, idx) => {
      const y0 = padT + idx * rowH;
      const cy = y0 + rowH * 0.5;
      const barH = Math.min(16, rowH * 0.52);
      const isSel = state.selectedDiploPair === p.pairKey;

      if (isSel) {
        ctx.fillStyle = 'rgba(217, 119, 6, 0.11)';
        ctx.fillRect(2, y0 + 1, W - 4, rowH - 2);
      }

      // Left pair label
      const sA = empStyle(p.empireA), sB = empStyle(p.empireB);
      ctx.font = `${isSel ? '800' : '700'} 10.4px "Inter", "PingFang SC", sans-serif`;
      ctx.textBaseline = 'middle';
      ctx.textAlign = 'right';
      ctx.fillStyle = isSel ? '#92400e' : '#1e293b';
      ctx.fillText(`${sA.short.slice(0, 4)} ↔ ${sB.short.slice(0, 4)}`, padL - 8, cy);

      // Draw continuous state-span ribbon
      for (const sp of (p.spans || [])) {
        const sx = xOfTurn(sp.s);
        const ex = Math.max(sx + (sp.state === 'War' ? 4.5 : 2), xOfTurn(sp.e));
        ctx.fillStyle = DIPLO_SPAN_COLORS[sp.state] || '#94a3b8';
        ctx.globalAlpha = (!state.selectedDiploPair || isSel) ? (sp.state === 'Unknown' ? 0.55 : 0.85) : 0.32;
        ctx.fillRect(sx, cy - barH * 0.5, ex - sx, barH);
      }
      ctx.globalAlpha = 1.0;

      // Highlight War flashes & Alliance onset directly on the ribbon
      for (const sp of (p.spans || [])) {
        if (sp.state === 'War') {
          const wx = xOfTurn(sp.s);
          ctx.save();
          ctx.fillStyle = '#991b1b';
          ctx.font = '800 9px "Inter", "PingFang SC", sans-serif';
          ctx.textAlign = 'center';
          ctx.fillText(`⚔T${sp.s}`, wx, cy - barH * 0.5 - 4);
          ctx.restore();
        } else if (sp.state === 'Alliance' && (xOfTurn(sp.e) - xOfTurn(sp.s)) >= 38) {
          const ax = xOfTurn(sp.s) + 4;
          ctx.save();
          ctx.fillStyle = '#ffffff';
          ctx.font = '700 9px "Inter", "PingFang SC", sans-serif';
          ctx.textAlign = 'left';
          ctx.fillText(`T${sp.s} Alliance`, ax, cy + 0.4);
          ctx.restore();
        }
      }

      // Telegram exchange burst ticks along bottom hairline of each ribbon
      const tgs = tgByPair.get(p.pairKey) || [];
      if (tgs.length > 0) {
        ctx.fillStyle = '#d97706';
        for (const tt of tgs) {
          if (tt < minT || tt > maxT) continue;
          const tx = xOfTurn(tt);
          ctx.fillRect(tx - 0.7, cy + barH * 0.5 - 3, 1.4, 4.5);
        }
      }

      state.diploRowHitboxes.push({ y0, y1: y0 + rowH, pairKey: p.pairKey });
    });
  }

  function renderBilateralTrackBox() {
    const box = document.getElementById('diploPairTrackBox');
    const clearBtn = document.getElementById('clearDiploPairBtn');
    if (!box) return;
    if (clearBtn) clearBtn.style.display = state.selectedDiploPair ? 'inline-flex' : 'none';

    const pairs = state.analytics?.diplomacyPairs || [];
    if (pairs.length === 0) {
      box.innerHTML = `<div class="cd-empty">Building the diplomacy and trade matrix…</div>`;
      return;
    }

    const showPairs = state.selectedDiploPair
      ? pairs.filter(p => p.pairKey === state.selectedDiploPair)
      : pairs;

    box.innerHTML = showPairs.map(p => {
      const sA = empStyle(p.empireA), sB = empStyle(p.empireB);
      const isSel = state.selectedDiploPair === p.pairKey;
      const evts = (p.events || []).filter(e => e.kind !== 'agreement' || /Free trade|Scientific agreement|Cultural agreement|All-resource trade|\u81ea\u7531|\u79d1\u7814|\u6587\u5316|\u5168\u9762/.test(e.label));
      const railHtml = evts.length > 0
        ? evts.slice(0, 7).map(ev => `<span class="diplo-node-pill ${esc(ev.kind)}">T${numText(ev.t)} ${esc(ev.label)}</span>`).join('<span style="color:var(--ink-tertiary); font-size:9.5px;">➔</span>')
        : `<span class="diplo-node-pill">${esc(p.stateZh)}${p.sinceTurn == null ? '' : ' (T' + numText(p.sinceTurn) + ')'}</span>`;

      const totalTrades = (p.tradesAtoB || 0) + (p.tradesBtoA || 0);
      const tradeStr = totalTrades > 0
        ? `Resource purchases: ${totalTrades} (${sA.short}: ${p.tradesAtoB} / ${sB.short}: ${p.tradesBtoA})${p.tradeRes?.length ? ` · ${p.tradeRes.slice(0, 3).join('/')}` : ''}`
        : 'No international resource trades';
      const grievStr = p.grievances > 0 ? ` · <span style="color:#b91c1c;">Grievances: ${numText(p.grievances, '0')}</span>` : '';

      return `
        <div class="diplo-pair-card ${isSel ? 'selected' : ''}" data-pairkey="${esc(p.pairKey)}">
          <div style="display:flex; justify-content:space-between; align-items:center; gap:6px;">
            <span><b style="color:${sA.color}">${esc(sA.short)}</b> ↔ <b style="color:${sB.color}">${esc(sB.short)}</b></span>
            <span style="font-size:10.3px; color:var(--ink-secondary); font-weight:700;">${esc(p.stateZh)} · War support ${numText(p.warSupportA)}/${numText(p.warSupportB)}</span>
          </div>
          <div style="font-size:10.2px; color:var(--ink-secondary);">📦 ${esc(tradeStr)}${grievStr}</div>
          <div class="diplo-timeline-rail">${railHtml}</div>
        </div>
      `;
    }).join('');

    box.querySelectorAll('[data-pairkey]').forEach(card => {
      card.onclick = () => {
        const pk = card.dataset.pairkey;
        state.selectedDiploPair = (state.selectedDiploPair === pk) ? '' : pk;
        state.sigDiplomacy = '';
        patchDiplomacyPane();
      };
    });
  }

  const diploGanttCanvas = document.getElementById('diploGanttCanvas');
  if (diploGanttCanvas) {
    diploGanttCanvas.addEventListener('click', e => {
      const rect = diploGanttCanvas.getBoundingClientRect();
      const my = e.clientY - rect.top;
      for (const hb of state.diploRowHitboxes) {
        if (my >= hb.y0 && my <= hb.y1) {
          state.selectedDiploPair = (state.selectedDiploPair === hb.pairKey) ? '' : hb.pairKey;
          state.sigDiplomacy = '';
          patchDiplomacyPane();
          return;
        }
      }
    });
  }

  document.getElementById('clearDiploPairBtn')?.addEventListener('click', () => {
    state.selectedDiploPair = '';
    state.sigDiplomacy = '';
    patchDiplomacyPane();
  });

  function patchDiplomacyPane(force = false) {
    const all = currentTelegrams();

    if (state.dockOpen && state.activePane === 'paneDiplomacy') {
      const ganttSig = `${state.selectedDiploPair}|${state.analytics?.readyCount || 0}|${state.analytics?.maxTurn || 0}|${all.length}|${state.dockWidth}`;
      if (force || ganttSig !== state.sigDiploGantt) {
        state.sigDiploGantt = ganttSig;
        drawDiplomacyGantt();
        renderBilateralTrackBox();
      }
    }

    let pairA = -1, pairB = -1;
    if (state.selectedDiploPair && state.selectedDiploPair.includes('-')) {
      const parts = state.selectedDiploPair.split('-').map(n => parseInt(n, 10));
      pairA = parts[0]; pairB = parts[1];
    }

    const list = all.filter(t => {
      if (pairA >= 0 && pairB >= 0) {
        return (t.senderEmpireIndex === pairA && t.recipientEmpireIndex === pairB)
            || (t.senderEmpireIndex === pairB && t.recipientEmpireIndex === pairA);
      }
      if (state.diploEmpFilter === 'all') return true;
      const id = parseInt(state.diploEmpFilter, 10);
      return t.senderEmpireIndex === id || t.recipientEmpireIndex === id;
    });

    const titleEl = document.getElementById('diploTelegramTitle');
    if (titleEl) {
      titleEl.textContent = (pairA >= 0 && pairB >= 0)
        ? `${empStyle(pairA).short} ↔ ${empStyle(pairB).short} messages (${list.length})`
        : state.telegramKey ? `Verified messages (${list.length})` : 'Message identity unverified';
    }

    const pageKey = JSON.stringify([state.telegramKey, state.diploEmpFilter, state.selectedDiploPair]);
    if (state.telegramPageKey !== pageKey) {
      state.telegramPage = 0;
      state.telegramPageKey = pageKey;
    }
    const pageSize = 40;
    const pages = Math.ceil(list.length / pageSize);
    state.telegramPage = Math.max(0, Math.min(state.telegramPage, pages - 1));
    const start = state.telegramPage * pageSize;
    const sig = JSON.stringify([pageKey, state.telegramPage, list.length, list[0]?.telegramId]);
    if (sig === state.sigDiplomacy) return;
    state.sigDiplomacy = sig;

    const el = document.getElementById('diplomacyList');
    el.innerHTML = list.length === 0
      ? `<div class="cd-empty">${!state.telegramKey ? 'Messages hidden. Match and load could not be verified.' :
          state.loadedTelegramCount < 0 ? 'Loading messages…' : 'No verified messages match these filters'}</div>`
      : list.slice(start, start + pageSize).map((t, i) => {
          const s = empStyle(t.senderEmpireIndex);
          const r = t.recipientEmpireIndex >= 0 ? empStyle(t.recipientEmpireIndex) : { short: 'Public announcement', color: '#8f6b2e' };
          return `
            <div class="diplomacy-letter" data-didx="${start + i}">
              <div class="dl-meta">
                <span><b style="color:${s.color}">${esc(s.short)}</b> ➔ <b style="color:${r.color}">${esc(r.short)}</b></span>
                <span>Turn ${esc(t.turn ?? '—')} · #${esc(t.telegramId ?? '')}</span>
              </div>
              <div class="dl-subj">${esc(t.subject || 'Untitled message')}</div>
              <div class="dl-body">${formatInlineHighlights(t.message || '')}</div>
            </div>
          `;
        }).join('');

    if (pages > 1) {
      el.insertAdjacentHTML('afterbegin', `<div class="seg-group">
        <button type="button" class="seg-btn" data-mail-step="-1" ${state.telegramPage===0 ? 'disabled' : ''}>Newer</button>
        <span>Page ${state.telegramPage + 1} / ${pages}</span>
        <button type="button" class="seg-btn" data-mail-step="1" ${state.telegramPage+1>=pages ? 'disabled' : ''}>Older</button>
      </div>`);
      el.querySelectorAll('[data-mail-step]').forEach(button => {
        button.onclick = () => {
          if (all !== currentTelegrams() || state.telegramPageKey !== pageKey) return;
          state.telegramPage += Number(button.dataset.mailStep);
          patchDiplomacyPane();
        };
      });
    }
    el.querySelectorAll('[data-didx]').forEach(card => {
      card.onclick = () => {
        if (all !== currentTelegrams() || state.telegramPageKey !== pageKey) return;
        const t = list[parseInt(card.dataset.didx, 10)];
        const setts = getActiveSettlements();
        const c1 = setts.find(s => s.empireIndex === t.senderEmpireIndex && s.isCapital) || setts.find(s => s.empireIndex === t.senderEmpireIndex);
        const c2 = setts.find(s => s.empireIndex === t.recipientEmpireIndex && s.isCapital) || setts.find(s => s.empireIndex === t.recipientEmpireIndex);
        if (c1 && c2) {
          state.selectedDiploArc = { x1: c1.col, y1: c1.row, x2: c2.col, y2: c2.row, color: empStyle(t.senderEmpireIndex).color };
          markMapDirty();
          flyToHex(Math.round((c1.col + c2.col) * 0.5), Math.round((c1.row + c2.row) * 0.5), 1.15);
        }
      };
    });
  }

  function patchAuditPane() {
    const d = state.dashboard;
    if (!d) return;
    const fbs = state.feedbacks.length > 0 ? state.feedbacks : (d.feedbacks || []);
    const errs = d.errorBreakdown || [];
    const sig = `${fbs.length}|${errs.map(e => e.errorCode + e.count).join(',')}`;
    if (sig === state.sigFeedback) return;
    state.sigFeedback = sig;

    document.getElementById('feedbackCountBadge').textContent = `Reports: ${fbs.length}`;
    document.getElementById('feedbackCardsList').innerHTML = fbs.map(f => {
      const st = empStyle(f.empireIndex);
      return `
        <div class="vis-op-card" style="--op-c:${st.color}; cursor:default;">
          <div class="voc-header">
            <div class="voc-title">
              <span class="voc-turn-tag">#${numText(f.feedbackId)} · T${numText(f.turn)}</span>
              <span style="color:${st.color}">${esc(st.short)}</span>
              <span class="v-chip">${esc(f.target)}</span>
            </div>
            <span class="${f.severity === 'high' ? 'tag-err' : 'tag-ok'}">${esc((f.severity || '').toUpperCase())}</span>
          </div>
          <div class="voc-summary"><b>Issue: </b>${formatInlineHighlights(f.issue)}</div>
          <div class="voc-summary" style="color:var(--ink-secondary);"><b>Suggestion: </b>${formatInlineHighlights(f.suggestion)}</div>
        </div>
      `;
    }).join('');

    const maxE = errs.length > 0 ? Math.max(1, Number(errs[0].count) || 1) : 1;
    document.getElementById('errorCodesList').innerHTML = errs.map(e => `
      <div class="stat-bar-item">
        <div class="sbi-top"><code>${esc(e.errorCode)}</code><b>${numText(e.count, '0')}</b></div>
        <div class="sbi-track"><div class="sbi-err" style="width:${pctNum((Number(e.count) / maxE) * 100)}%"></div></div>
      </div>
    `).join('');
  }

  // ==================== UI CONTROLS & FREE CONTINUOUS DOCK RESIZER ====================
  function redrawActiveAnalyticalCanvases() {
    if (!state.dockOpen) return;
    if (state.activePane === 'paneOverview') drawPrecisionChart(true);
    else if (state.activePane === 'paneInstitutions') patchInstitutionsPane(true);
    else if (state.activePane === 'paneDiplomacy') patchDiplomacyPane(true);
  }

  function applyDockWidth(rawPx, persist = true) {
    if (!rightDock) return;
    const minW = 360;
    const maxW = Math.max(440, window.innerWidth - 28);
    const w = Math.round(Math.max(minW, Math.min(maxW, rawPx)));
    state.dockWidth = w;
    rightDock.style.width = `${w}px`;
    rightDock.classList.toggle('dock-med', w >= 650);
    rightDock.classList.toggle('dock-wide', w >= 940);
    if (persist) {
      try { localStorage.setItem('hk_dock_width', String(w)); } catch {}
    }
    markMapDirty();
  }

  // Restore saved user panel width cleanly
  (() => {
    try {
      const saved = parseInt(localStorage.getItem('hk_dock_width') || '', 10);
      if (Number.isFinite(saved) && saved >= 360) applyDockWidth(saved, false);
      else applyDockWidth(484, false);
    } catch { applyDockWidth(484, false); }
  })();

  // Continuous Left-Edge Drag Resize Splitter (with ResizeObserver live redraw!)
  const dockResizeHandle = document.getElementById('dockResizeHandle');
  if (dockResizeHandle && rightDock) {
    let resizing = false;
    dockResizeHandle.addEventListener('pointerdown', e => {
      e.preventDefault();
      resizing = true;
      rightDock.classList.add('resizing');
      document.body.style.cursor = 'ew-resize';
      if (dockResizeHandle.setPointerCapture) dockResizeHandle.setPointerCapture(e.pointerId);
    });
    dockResizeHandle.addEventListener('pointermove', e => {
      if (!resizing) return;
      const newW = window.innerWidth - 12 - e.clientX;
      applyDockWidth(newW, false);
    });
    const stopResize = e => {
      if (!resizing) return;
      resizing = false;
      rightDock.classList.remove('resizing');
      document.body.style.cursor = '';
      if (e && dockResizeHandle.releasePointerCapture) {
        try { dockResizeHandle.releasePointerCapture(e.pointerId); } catch {}
      }
      applyDockWidth(state.dockWidth, true);
      redrawActiveAnalyticalCanvases();
    };
    dockResizeHandle.addEventListener('pointerup', stopResize);
    dockResizeHandle.addEventListener('pointercancel', stopResize);
    dockResizeHandle.addEventListener('dblclick', () => {
      const targetW = state.dockWidth < 620 ? Math.round(window.innerWidth * 0.56) : 484;
      applyDockWidth(targetW, true);
      redrawActiveAnalyticalCanvases();
    });

    if (typeof ResizeObserver !== 'undefined') {
      let rafResize = 0;
      const ro = new ResizeObserver(() => {
        if (rafResize) cancelAnimationFrame(rafResize);
        rafResize = requestAnimationFrame(() => {
          rafResize = 0;
          redrawActiveAnalyticalCanvases();
        });
      });
      ro.observe(rightDock);
    }
  }

  function setDockOpen(open) {
    state.dockOpen = open;
    rightDock.classList.toggle('collapsed', !open);
    document.getElementById('toggleDockLabel').textContent = open ? 'Hide' : 'Show';
    document.querySelectorAll('[data-pane]').forEach(b => b.classList.toggle('active', open && b.dataset.pane === state.activePane));
    fitInhabitedWorld(false);
    if (open) setTimeout(redrawActiveAnalyticalCanvases, 90);
  }

  function switchPane(paneId) {
    state.activePane = paneId;
    const titles = {
      paneOverview: 'Trends and contributing events',
      paneInstitutions: 'Institutions · Religion, civics and wonders',
      paneDynasty: 'City production, actions and strategy',
      paneDiplomacy: 'Diplomacy · Relations, trade and messages',
      paneAudit: 'Model feedback and rejections'
    };
    document.getElementById('dockTitle').textContent = titles[paneId] || 'Data panel';
    document.querySelectorAll('.dock-pane').forEach(p => p.classList.toggle('active', p.id === paneId));
    setDockOpen(true);
    if (paneId === 'paneOverview') {
      if (state.chartMetric === 'turnElapsed' || !state.analytics?.series?.length) fetchTurnHistoryIfNeeded();
      patchOverviewPane();
    } else if (paneId === 'paneDynasty') {
      fetchEmpireBrain(state.selectedEmp);
      patchDynastyPane();
    } else if (paneId === 'paneInstitutions') {
      if (!state.analytics) fetchAnalytics();
      setTimeout(() => patchInstitutionsPane(true), 40);
    } else if (paneId === 'paneDiplomacy') {
      if (!state.analytics) fetchAnalytics();
      fetchTelegramsIfNeeded();
      setTimeout(() => patchDiplomacyPane(true), 40);
    } else if (paneId === 'paneAudit') {
      fetchFeedbacksIfNeeded();
      patchAuditPane();
    }
  }

  function syncDynamicEmpireSelectors() {
    const emps = state.dashboard?.empires || [];
    if (emps.length === 0) return;
    const sig = emps.map(e => `${e.empireIndex}:${empStyle(e.empireIndex).short}:${empStyle(e.empireIndex).rawHex}`).join('|');
    if (sig === state.sigEmpireSelectors) return;
    state.sigEmpireSelectors = sig;

    const scopeBox = document.getElementById('chartEmpireScopeBtns');
    if (scopeBox) {
      scopeBox.innerHTML = `<button class="seg-btn ${state.chartEmpireScope === 'all' ? 'active' : ''}" data-scope="all">All empires</button>` +
        emps.map(e => {
          const st = empStyle(e.empireIndex);
          return `<button class="seg-btn ${String(state.chartEmpireScope) === String(e.empireIndex) ? 'active' : ''}" data-scope="${numText(e.empireIndex, '')}"><i class="emp-dot-swatch" style="background:${st.rawHex}"></i>${esc(st.short)}</button>`;
        }).join('');
      scopeBox.querySelectorAll('.seg-btn').forEach(b => {
        b.onclick = () => {
          state.chartEmpireScope = b.dataset.scope;
          scopeBox.querySelectorAll('.seg-btn').forEach(x => x.classList.toggle('active', x === b));
          drawPrecisionChart();
        };
      });
    }

    const dynBox = document.getElementById('dynastySelectBtns');
    if (dynBox) {
      dynBox.innerHTML = emps.map(e => {
        const st = empStyle(e.empireIndex);
        return `<button class="seg-btn ${e.empireIndex === state.selectedEmp ? 'active' : ''}" data-emp="${numText(e.empireIndex, '')}"><i class="emp-dot-swatch" style="background:${st.rawHex}"></i>E${numText(e.empireIndex)} ${esc(st.short)}</button>`;
      }).join('');
      dynBox.querySelectorAll('.seg-btn').forEach(b => {
        b.onclick = () => {
          state.selectedEmp = parseInt(b.dataset.emp, 10);
          state.sigDynastyVisuals = ''; state.sigDynastyOps = ''; state.sigScoreboard = '';
          syncDynastySelectButtons();
          fetchEmpireBrain(state.selectedEmp);
          patchDynastyPane();
          patchTopHeaderAndScoreboard();
          focusEmpireAndInspect(state.selectedEmp, false);
        };
      });
    }

    const dipBox = document.getElementById('diploEmpBtns');
    if (dipBox) {
      dipBox.innerHTML = `<button class="seg-btn ${state.diploEmpFilter === 'all' ? 'active' : ''}" data-emp="all">All messages</button>` +
        emps.map(e => {
          const st = empStyle(e.empireIndex);
          return `<button class="seg-btn ${String(state.diploEmpFilter) === String(e.empireIndex) ? 'active' : ''}" data-emp="${numText(e.empireIndex, '')}"><i class="emp-dot-swatch" style="background:${st.rawHex}"></i>${esc(st.short)}</button>`;
        }).join('');
      dipBox.querySelectorAll('.seg-btn').forEach(b => {
        b.onclick = () => {
          state.selectedDiploPair = '';
          state.diploEmpFilter = b.dataset.emp;
          state.sigDiplomacy = '';
          dipBox.querySelectorAll('.seg-btn').forEach(x => x.classList.toggle('active', x === b));
          patchDiplomacyPane();
        };
      });
    }
  }

  function syncDynastySelectButtons() {
    document.querySelectorAll('#dynastySelectBtns .seg-btn').forEach(b => {
      b.classList.toggle('active', parseInt(b.dataset.emp, 10) === state.selectedEmp);
    });
  }

  document.querySelectorAll('[data-pane]').forEach(btn => {
    btn.onclick = () => {
      if (state.dockOpen && state.activePane === btn.dataset.pane) setDockOpen(false);
      else switchPane(btn.dataset.pane);
    };
  });

  document.getElementById('toggleDockBtn').onclick = () => setDockOpen(!state.dockOpen);
  document.getElementById('closeDockBtn').onclick = () => setDockOpen(false);

  document.querySelectorAll('#instSubTabs .seg-btn').forEach(b => {
    b.onclick = () => {
      state.instSubTab = b.dataset.sub;
      document.querySelectorAll('#instSubTabs .seg-btn').forEach(x => x.classList.toggle('active', x === b));
      setTimeout(patchInstitutionsPane, 15);
    };
  });

  document.getElementById('feedWidgetToggle').onclick = () => {
    const w = document.getElementById('liveFeedWidget');
    w.classList.toggle('minimized');
    document.getElementById('feedToggleChevron').textContent = w.classList.contains('minimized') ? '▴' : '▾';
    fitInhabitedWorld(false);
  };

  document.querySelectorAll('[data-pinmode]').forEach(btn => {
    btn.onclick = () => {
      state.pinMode = btn.dataset.pinmode;
      document.querySelectorAll('[data-pinmode]').forEach(b => b.classList.toggle('active', b === btn));
      state.sigTicker = '';
      patchLiveTicker();
      markMapDirty();
    };
  });

  document.getElementById('zoomModeToggleBtn').onclick = () => {
    const rScreen = HEX_R * state.cam.tzoom;
    if (rScreen < 15.5) {
      // Glide smoothly into Tactical District Close-up centered on selected empire's capital
      const setts = getActiveSettlements();
      const cap = setts.find(s => s.empireIndex === state.selectedEmp && s.isCapital)
               || setts.find(s => s.empireIndex === state.selectedEmp)
               || setts[0];
      if (cap) flyToHex(cap.col, cap.row, 1.85);
      else { state.cam.tzoom = 1.85; markMapDirty(); }
    } else {
      // Glide smoothly out to Full Strategic World Political Map!
      state.selectedDiploArc = null;
      fitInhabitedWorld(false);
    }
  };

  // ==================== TOP-BAR TIMELINE SCRUBBER & EVOLUTION PLAYBACK CONTROLS ====================
  const scrubberTrack = document.getElementById('turnScrubberTrack');
  const scrubTooltip = document.getElementById('turnScrubTooltip');

  function computeScrubTargetFromClientX(clientX) {
    const d = state.dashboard;
    if (!d || !scrubberTrack) return null;
    const rect = scrubberTrack.getBoundingClientRect();
    const rel = Math.max(0, Math.min(1, (clientX - rect.left) / Math.max(1, rect.width)));
    const maxTurns = Math.max(1, d.maxTurns || 600);
    const liveTurn = Math.max(1, d.liveTurn || 1);
    const rawTurn = Math.max(1, Math.round(rel * maxTurns));
    const tl = state.timeline;
    const minAvail = tl?.minTurn > 0 ? tl.minTurn : 1;
    const maxAvail = tl?.maxTurn > 0 ? tl.maxTurn : liveTurn;
    return { rel, rawTurn, clampedTurn: Math.max(minAvail, Math.min(maxAvail, rawTurn)), liveTurn, maxTurns, maxAvail };
  }

  function applyScrubPointer(clientX) {
    const info = computeScrubTargetFromClientX(clientX);
    if (!info) return;

    if (scrubTooltip) {
      const clampedPct = Math.min(100, (info.clampedTurn / info.maxTurns) * 100);
      scrubTooltip.style.left = `${clampedPct}%`;
      if (state.timeline?.indexing && (!state.timeline.frames || state.timeline.frames.length < 3)) {
        scrubTooltip.textContent = `Indexing ${state.timeline.readyCount}/${state.timeline.totalCount}`;
      } else if (info.rawTurn >= info.liveTurn) {
        scrubTooltip.textContent = `Live T${info.liveTurn}`;
      } else {
        scrubTooltip.textContent = `T${info.clampedTurn}`;
      }
    }

    if (info.rawTurn >= info.liveTurn && state.replayMode) {
      exitReplayMode();
    } else if (info.rawTurn < info.liveTurn || state.replayMode) {
      enterReplayTurn(info.clampedTurn);
    }
  }

  if (scrubberTrack) {
    scrubberTrack.addEventListener('pointerdown', e => {
      e.preventDefault();
      state.replayScrubbing = true;
      state.replayPlaying = false;
      scrubberTrack.classList.add('dragging');
      if (scrubberTrack.setPointerCapture) scrubberTrack.setPointerCapture(e.pointerId);
      applyScrubPointer(e.clientX);
    });

    scrubberTrack.addEventListener('pointermove', e => {
      if (state.replayScrubbing) {
        applyScrubPointer(e.clientX);
      } else if (scrubTooltip) {
        const info = computeScrubTargetFromClientX(e.clientX);
        if (!info) return;
        const pct = Math.min(100, (info.clampedTurn / info.maxTurns) * 100);
        scrubTooltip.style.left = `${pct}%`;
        if (state.timeline?.indexing && (!state.timeline.frames || state.timeline.frames.length < 3)) {
          scrubTooltip.textContent = `Indexing ${state.timeline.readyCount}/${state.timeline.totalCount}`;
        } else if (info.rawTurn >= info.liveTurn) {
          scrubTooltip.textContent = `Live T${info.liveTurn}`;
        } else {
          scrubTooltip.textContent = `Replay T${info.clampedTurn}`;
        }
      }
    });

    const endScrub = e => {
      if (!state.replayScrubbing) return;
      state.replayScrubbing = false;
      scrubberTrack.classList.remove('dragging');
      if (e && scrubberTrack.releasePointerCapture) {
        try { scrubberTrack.releasePointerCapture(e.pointerId); } catch {}
      }
    };
    scrubberTrack.addEventListener('pointerup', endScrub);
    scrubberTrack.addEventListener('pointercancel', endScrub);
  }

  document.getElementById('replayPlayBtn')?.addEventListener('click', toggleReplayPlay);
  document.getElementById('replaySpeedBtn')?.addEventListener('click', cycleReplaySpeed);
  document.getElementById('returnLiveBtn')?.addEventListener('click', exitReplayMode);

  window.addEventListener('keydown', e => {
    const tag = (e.target?.tagName || '').toLowerCase();
    if (tag === 'input' || tag === 'textarea' || tag === 'select') return;
    if (e.key === 'ArrowLeft') {
      const frames = state.timeline?.frames;
      if (!frames || frames.length === 0) return;
      e.preventDefault();
      state.replayPlaying = false;
      const curIdx = state.replayMode ? state.replayFrameIdx : frames.length;
      applyReplayFrameByIndex(Math.max(0, curIdx - 1));
    } else if (e.key === 'ArrowRight') {
      if (!state.replayMode) return;
      const frames = state.timeline?.frames;
      if (!frames || frames.length === 0) return;
      e.preventDefault();
      state.replayPlaying = false;
      if (state.replayFrameIdx >= frames.length - 1) exitReplayMode();
      else applyReplayFrameByIndex(state.replayFrameIdx + 1);
    } else if (e.key === ' ' && state.replayMode) {
      e.preventDefault();
      toggleReplayPlay();
    } else if (e.key === 'Escape' && state.replayMode) {
      exitReplayMode();
    }
  });

  document.getElementById('recenterMapBtn').onclick = () => { state.selectedDiploArc = null; fitInhabitedWorld(false); };

  document.getElementById('toggleSyncBtn').onclick = e => {
    state.autoSync = !state.autoSync;
    e.currentTarget.classList.toggle('active', state.autoSync);
    e.currentTarget.textContent = state.autoSync ? 'Sync' : 'Paused';
  };

  document.getElementById('runSelect').onchange = e => {
    exitReplayMode();
    state.runId = e.target.value;
    state.syncInFlight = false;
    state.dashboard = null;
    state.timeline = null;
    state.analytics = null;
    clearTelegrams();
    document.getElementById('diploPairTrackBox')?.replaceChildren();
    state.feedbacks = [];
    state.loadedFeedbackCount = -1;
    state.turnHistory = [];
    state.loadedTurnHistoryCount = -1;
    state.chartLockedTurn = -1;
    state.selectedDiploPair = '';
    state.worldMap = null;
    state.mapExploredCount = 0;
    state.lastMapTurn = -1;
    state.lastCompletedTurns = -1;
    state.lastBakedUrbanSig = '';
    state.lastBakedTerrSig = '';
    state.lastMapDynamicSig = '';
    state.sigChartRender = '';
    state.sigInstitutions = '';
    state.sigDiploGantt = '';
    state.sigDiplomacy = '';
    state.sigFeedback = '';
    state.cam.initialized = false; state.brainData = {}; state.dynamicEmpires.clear(); state.outpostPatterns.clear(); state.sigEmpireSelectors = '';
    markMapDirty();
    if (typeof syncResearchExportControls === 'function') syncResearchExportControls();
    if (typeof syncParityControls === 'function') syncParityControls(true);
    syncTelemetry();
  };

  document.querySelectorAll('#chartMetricBtns .seg-btn').forEach(b => {
    b.onclick = () => {
      state.chartMetric = b.dataset.m;
      state.chartLockedTurn = -1;
      document.querySelectorAll('#chartMetricBtns .seg-btn').forEach(x => x.classList.toggle('active', x === b));
      if (state.chartMetric === 'turnElapsed') fetchTurnHistoryIfNeeded();
      drawPrecisionChart(true);
    };
  });

  document.querySelectorAll('#dynastyOpFilterBtns .seg-btn').forEach(b => {
    b.onclick = () => {
      state.empOpFilter = b.dataset.f;
      state.sigDynastyOps = '';
      document.querySelectorAll('#dynastyOpFilterBtns .seg-btn').forEach(x => x.classList.toggle('active', x === b));
      patchDynastyPane();
    };
  });

  document.querySelectorAll('#brainTabBtns .seg-btn').forEach(b => {
    b.onclick = () => {
      state.brainTab = b.dataset.b;
      state.sigBrain = '';
      document.querySelectorAll('#brainTabBtns .seg-btn').forEach(x => x.classList.toggle('active', x === b));
      patchBrainReader();
    };
  });

  const _cmpBtn = document.getElementById('compareRunsBtn');
  if (_cmpBtn) _cmpBtn.onclick = () => runComparePanel();
  const _parityBtn = document.getElementById('btnRunParityCheck');
  if (_parityBtn) _parityBtn.onclick = () => runParityCheck();
  for (const _pid of ['parityTurnInput', 'paritySeatInput']) {
    const _pinp = document.getElementById(_pid);
    if (_pinp) _pinp.oninput = () => syncParityControls();
  }
  const _cmpSel = document.getElementById('compareRunSelect');
  if (_cmpSel) {
    _cmpSel.onchange = () => {
      const checklist = document.getElementById('compareRunsChecklist');
      if (checklist && _cmpSel.value) {
        const boxes = Array.from(checklist.querySelectorAll('input[type="checkbox"]'));
        const target = boxes.find(b => b.value === _cmpSel.value);
        if (target && !target.checked && boxes.filter(b => b.checked).length < MAX_UI_COMPARE_RUNS) {
          target.checked = true;
        }
      }
      syncResearchExportControls();
    };
  }

  window.addEventListener('resize', () => {
    syncDockTopOffset(true);
    applyDockWidth(state.dockWidth, false);
    markMapDirty();
    redrawActiveAnalyticalCanvases();
  });

  if (typeof document.addEventListener === 'function') {
    document.addEventListener('click', ev => {
      const fly = ev.target?.closest?.('[data-hk-fly]');
      if (fly) {
        if (fly.dataset.hkStop === '1') ev.stopPropagation();
        const parts = (fly.dataset.hkFly || '').split(',').map(Number);
        if (parts.length === 2 && Number.isFinite(parts[0]) && Number.isFinite(parts[1])) {
          window.__hkFlyTo(parts[0], parts[1]);
        }
        return;
      }
      const jump = ev.target?.closest?.('[data-hk-jump]');
      if (jump) {
        if (jump.dataset.hkStop === '1') ev.stopPropagation();
        const turn = Number(jump.dataset.hkJump);
        if (Number.isFinite(turn)) window.__hkJumpTurn(turn);
      }
    }, true);
  }

  function esc(s) {
    return String(s ?? '').replace(/&/g, '&amp;').replace(/</g, '&lt;').replace(/>/g, '&gt;').replace(/"/g, '&quot;').replace(/'/g, '&#39;');
  }
  function numText(v, fallback = '—') {
    if (v == null || v === '') return fallback;
    if (typeof v === 'number') return Number.isFinite(v) ? String(v) : fallback;
    return esc(String(v));
  }
  function pctNum(v) {
    const n = Number(v);
    return Number.isFinite(n) ? Math.max(0, Math.min(100, n)) : 0;
  }
  function compactNum(n) {
    const v = Number(n);
    if (!Number.isFinite(v)) return numText(n, '0');
    if (v >= 1e6) return (v / 1e6).toFixed(2) + 'M';
    if (v >= 1e3) return (v / 1e3).toFixed(1) + 'K';
    return String(v);
  }
  function signed(n) { return !Number.isFinite(n) ? '—' : (Math.round(n) >= 0 ? '+' : '') + Math.round(n); }
  function reading(v, suffix = '', digits = 0) {
    return Number.isFinite(v) ? Number(v.toFixed(digits)) + suffix : '—';
  }
  function rankLabel(e) {
    return Number.isInteger(e.fameRank) && e.fameRank >= 0 ? e.fameRank + 1 : '—';
  }
  function metricDelta(prev, cur, id, key) {
    const a = prev?.empires?.[id]?.[key], b = cur?.empires?.[id]?.[key];
    return Number.isFinite(a) && Number.isFinite(b) && cur.turn === prev.turn + 1 ? b - a : null;
  }
  function metricSegments(rows, id, key, xAt, yAt) {
    const segments = [];
    let segment;
    rows.forEach((row, i) => {
      const v = row.empires?.[id]?.[key];
      if (!Number.isFinite(v)) { segment = null; return; }
      if (!segment || rows[i - 1].turn + 1 !== row.turn) segments.push(segment = []);
      segment.push({ x: xAt(i), y: yAt(v) });
    });
    return segments;
  }
  function signedDec(n) { const v = Math.round((n ?? 0) * 10) / 10; return v >= 0 ? `+${v}` : `${v}`; }

  (async function boot() {
    requestAnimationFrame(animationFrame);
    await fetchRuns();
    await syncTelemetry();
    setInterval(() => {
      if (state.autoSync) {
        syncTelemetry();
        if (state.dockOpen && state.activePane === 'paneDynasty') fetchEmpireBrain(state.selectedEmp);
      }
    }, 3000);
  })();
})();
