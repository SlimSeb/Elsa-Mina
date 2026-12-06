// Receives the battle rooms' messages from hook.js, forwards them in order to the assistant server (through
// background.js) and shows its advice in a panel over the battle, highlighting the recommended button. The panel has a
// tab per strategy the server offers (the deep search, the one-turn search, each model alone): a strategy only runs
// when its tab is shown.
(() => {
  'use strict';

  const SOURCE = 'elsamina-battle-assistant';
  const RETRY_MS = 3000;
  const TICK_MS = 500;
  // A long battle is a few thousand frames; past this the log stops being kept and can't be replayed
  const MAX_LOG_FRAMES = 20000;
  const PANEL_ID = 'elsamina-assistant';
  const HIGHLIGHT_CLASS = 'ema-highlight';
  // The Tera checkbox: classic client, new client
  const TERA_SELECTOR = 'input[name="terastallize"], input[name="tera"]';
  const TYPE_COLORS = {
    Normal: '#9fa19f', Fire: '#e62829', Water: '#2980ef', Electric: '#d8b000', Grass: '#3fa129', Ice: '#3dcef3',
    Fighting: '#ff8000', Poison: '#9141cb', Ground: '#915121', Flying: '#5c8ec5', Psychic: '#ef4179', Bug: '#91a119',
    Rock: '#afa981', Ghost: '#704170', Dragon: '#5060e1', Dark: '#624d4e', Steel: '#60a1b8', Fairy: '#ef70ef',
    Stellar: '#40b5a5',
  };

  const settings = { enabled: true, collapsed: false, panelPosition: null };
  const rooms = new Map();
  const server = { online: null, message: '' };
  // The tab clicked last; null: the server's first available strategy (the deep search)
  let selectedStrategy = null;
  let retryTimer = null;
  let panel = null;
  let renderedKey = '';
  let highlighted = [];

  // ---- Settings --------------------------------------------------------------------------------------------------

  browser.storage.local.get(settings).then((stored) => {
    Object.assign(settings, stored);
    render();
  });

  browser.storage.onChanged.addListener((changes, area) => {
    if (area !== 'local') {
      return;
    }
    const wasEnabled = settings.enabled;
    for (const [key, { newValue }] of Object.entries(changes)) {
      if (key in settings) {
        settings[key] = newValue;
      }
    }
    if (settings.enabled && !wasEnabled) {
      // The frames received meanwhile were not sent: replay each battle from its start
      for (const room of rooms.values()) {
        room.needsReset = true;
        pump(room);
      }
    }
    if (changes.serverUrl) {
      retryNow();
    }
    renderedKey = '';
    render();
  });

  // ---- Frames from the page --------------------------------------------------------------------------------------

  window.addEventListener('message', (event) => {
    const data = event.data;
    if (event.source !== window || !data || data.source !== SOURCE) {
      return;
    }
    if (typeof data.frame === 'string') {
      onFrame(data.frame);
    } else if (typeof data.roomId === 'string' && typeof data.choice === 'string') {
      onChoice(data.roomId, data.choice);
    }
  });

  function getRoom(roomId) {
    let room = rooms.get(roomId);
    if (!room) {
      room = {
        roomId, log: [], complete: false, queue: [], inFlight: false, needsReset: false,
        advice: null, partial: false, analyses: {}, chosen: null, turn: 0,
      };
      rooms.set(roomId, room);
    }
    return room;
  }

  function onFrame(frame) {
    const newline = frame.indexOf('\n');
    const roomId = frame.slice(1, newline === -1 ? undefined : newline).trim();
    const room = getRoom(roomId);
    if (frame.includes('\n|init|battle')) {
      // A new battle, or Showdown sending the whole log again (reconnect, page reload)
      Object.assign(room, { log: [], complete: true, queue: [], needsReset: false, advice: null, analyses: {},
        chosen: null });
    }
    if (room.log.length < MAX_LOG_FRAMES) {
      room.log.push(frame);
    } else {
      room.complete = false;
    }
    room.queue.push(frame);
    if (frame.includes('\n|deinit')) {
      rooms.delete(roomId);
    }
    pump(room);
    render();
  }

  function onChoice(roomId, choice) {
    const room = rooms.get(roomId);
    if (room) {
      room.chosen = choice || null;
      render();
    }
  }

  // ---- Server ----------------------------------------------------------------------------------------------------

  function send(message) {
    return browser.runtime.sendMessage(message).catch((error) => ({ error: String(error) }));
  }

  // One request per room at a time, so the server applies the frames in order
  async function pump(room) {
    if (!settings.enabled || room.inFlight || (!room.needsReset && room.queue.length === 0)) {
      return;
    }
    const reset = room.needsReset && room.complete;
    const frames = reset ? room.log.slice() : room.queue;
    room.queue = [];
    room.needsReset = false;
    room.inFlight = true;
    const reply = await send({ type: 'frames', roomId: room.roomId, frames, reset });
    room.inFlight = false;

    if (reply.error) {
      setServer(false, reply.error);
      if (reset) {
        room.needsReset = true;
      } else {
        room.queue = frames.concat(room.queue);
      }
      scheduleRetry();
      render();
      return;
    }

    setServer(true, '');
    if (reply.partial && room.complete && !reset) {
      // The server restarted mid-battle: give it the battle from its start
      room.needsReset = true;
    } else {
      applyAdvice(room, reply);
    }
    pump(room);
  }

  function applyAdvice(room, advice) {
    room.partial = advice.partial;
    room.turn = advice.turn;
    if (advice.status !== 'unchanged') {
      if (advice.status === 'advice' && advice.rqid !== room.advice?.rqid) {
        room.chosen = null;
      }
      room.advice = advice;
      // Each strategy's advice for this decision, by name: { status: 'running' } until the server answers
      room.analyses = {};
      if (advice.status === 'advice') {
        analyze(room, advice, activeStrategy(advice));
      }
    }
    render();
  }

  // Runs a strategy on the decision, once: only the tab shown asks
  async function analyze(room, advice, name) {
    if (!name || room.analyses[name]) {
      return;
    }
    room.analyses[name] = { status: 'running' };
    render();
    const timeoutSeconds = advice.strategies?.find((strategy) => strategy.name === name)?.timeoutSeconds;
    const reply = await send({ type: 'analysis', roomId: room.roomId, rqid: advice.rqid, strategy: name,
      timeoutSeconds });
    if (room.advice !== advice) {
      return;
    }
    room.analyses[name] = reply.error ? { status: 'failed', message: reply.error } : reply;
    // The deep search ran the one-turn search first: its tab is ready too
    const oneTurn = reply.oneTurn;
    if (oneTurn?.strategy && !room.analyses[oneTurn.strategy]) {
      room.analyses[oneTurn.strategy] = oneTurn;
    }
    render();
  }

  function activeStrategy(advice) {
    const available = (advice?.strategies ?? []).filter((strategy) => strategy.available);
    return (available.find((strategy) => strategy.name === selectedStrategy) ?? available[0])?.name ?? null;
  }

  function selectStrategy(name) {
    selectedStrategy = name;
    const room = visibleRoom();
    if (room?.advice?.status === 'advice') {
      analyze(room, room.advice, activeStrategy(room.advice));
    }
    render();
  }

  function isReady(analysis) {
    return analysis?.status === 'analyzed' || analysis?.status === 'skipped';
  }

  function setServer(online, message) {
    server.online = online;
    server.message = message;
  }

  function scheduleRetry() {
    if (retryTimer === null) {
      retryTimer = setTimeout(retryNow, RETRY_MS);
    }
  }

  function retryNow() {
    clearTimeout(retryTimer);
    retryTimer = null;
    for (const room of rooms.values()) {
      pump(room);
    }
  }

  // ---- Panel -----------------------------------------------------------------------------------------------------

  // The battle on screen: Showdown hides the rooms it doesn't show
  function visibleRoom() {
    let shown = null;
    for (const room of rooms.values()) {
      const element = document.getElementById(`room-${room.roomId}`);
      if (element && element.offsetParent !== null && (!shown || room.advice)) {
        shown = room;
      }
    }
    return shown;
  }

  // The shown tab's choice; the first model's while it runs, or when it fails
  function recommendedAction(room) {
    const advice = room.advice;
    if (advice?.status !== 'advice') {
      return null;
    }
    const analysis = room.analyses[activeStrategy(advice)];
    return isReady(analysis) && typeof analysis.best === 'number' ? analysis.best : advice.best;
  }

  function render() {
    if (!document.body) {
      return;
    }
    const room = settings.enabled ? visibleRoom() : null;
    const key = room === null ? '' : JSON.stringify([room.roomId, room.advice, room.analyses, selectedStrategy,
      room.chosen, room.partial, room.complete, room.turn, server, settings.collapsed]);
    if (key !== renderedKey) {
      renderedKey = key;
      if (room === null) {
        panel?.remove();
        panel = null;
      } else {
        drawPanel(room);
      }
    }
    highlight(room);
  }

  function element(tag, className, text) {
    const node = document.createElement(tag);
    if (className) {
      node.className = className;
    }
    if (text !== undefined) {
      node.textContent = text;
    }
    return node;
  }

  function ensurePanel() {
    if (panel?.isConnected) {
      return panel;
    }
    panel = element('div', 'ema-panel');
    panel.id = PANEL_ID;
    const position = settings.panelPosition;
    if (position) {
      panel.style.left = `${Math.min(position.left, window.innerWidth - 80)}px`;
      panel.style.top = `${Math.min(position.top, window.innerHeight - 40)}px`;
      panel.style.right = 'auto';
      panel.style.bottom = 'auto';
    }
    document.body.appendChild(panel);
    return panel;
  }

  function drawPanel(room) {
    const root = ensurePanel();
    root.replaceChildren();
    const advice = room.advice;

    const header = element('div', 'ema-header');
    header.append(element('span', 'ema-title', 'Battle assistant'));
    if (advice?.turn) {
      header.append(element('span', 'ema-turn', `Turn ${advice.turn}`));
    }
    const collapse = element('button', 'ema-collapse', settings.collapsed ? '+' : '–');
    collapse.title = settings.collapsed ? 'Expand' : 'Collapse';
    collapse.addEventListener('click', () => browser.storage.local.set({ collapsed: !settings.collapsed }));
    header.append(collapse);
    makeDraggable(root, header);
    root.append(header);
    if (settings.collapsed) {
      return;
    }

    const body = element('div', 'ema-body');
    root.append(body);
    if (server.online === false) {
      body.append(element('div', 'ema-message ema-error', `${server.message}. Start it with "dotnet run" in ` +
        'tools/showdown-assistant/server: the battle is sent again once it answers.'));
      return;
    }
    if (!advice) {
      // Requests only come to the players: by turn 2 without one, this battle is someone else's
      body.append(element('div', 'ema-message', room.turn >= 2
        ? 'Spectating: advice only shows in your own battles.'
        : 'Waiting for your next decision…'));
      return;
    }

    switch (advice.status) {
      case 'advice':
        drawAdvice(body, room, advice);
        break;
      case 'waiting':
        body.append(element('div', 'ema-message', 'Waiting for the opponent…'));
        break;
      case 'over':
      case 'closed':
        body.append(element('div', 'ema-message', 'Battle over.'));
        break;
      default:
        body.append(element('div', 'ema-message', advice.message || 'No advice for this choice.'));
    }

    if (advice.format && !advice.isTrainedFormat) {
      body.append(element('div', 'ema-note', `The model learned gen9randombattle: in ${advice.format} its ` +
        'advice is a guess.'));
    }
    if (room.partial && !room.complete) {
      body.append(element('div', 'ema-note', 'The server missed the start of this battle: reload the page ' +
        'for accurate advice.'));
    }
  }

  function drawTabs(body, advice) {
    const strategies = advice.strategies ?? [];
    if (strategies.length < 2) {
      return;
    }
    const active = activeStrategy(advice);
    const tabs = element('div', 'ema-tabs');
    for (const strategy of strategies) {
      const tab = element('button', 'ema-tab', strategy.label);
      tab.type = 'button';
      tab.value = strategy.name;
      tab.title = strategy.available ? strategy.description : `${strategy.description}.\n${strategy.message}.`;
      if (strategy.name === active) {
        tab.classList.add('ema-tab-active');
      }
      if (strategy.available) {
        tab.addEventListener('click', () => selectStrategy(strategy.name));
      } else {
        tab.classList.add('ema-tab-off');
        tab.disabled = true;
      }
      tabs.append(tab);
    }
    body.append(tabs);
  }

  function drawAdvice(body, room, advice) {
    drawTabs(body, advice);
    const strategy = (advice.strategies ?? []).find((candidate) => candidate.name === activeStrategy(advice));
    const analysis = strategy ? room.analyses[strategy.name] : null;
    const ready = isReady(analysis);
    // A search's rows: its candidates have a score, the others weren't searched
    const searched = ready && analysis.kind !== 'model';

    const value = ready && typeof analysis.value === 'number' ? analysis.value : advice.value;
    if (typeof value === 'number') {
      const evaluation = element('div', 'ema-eval');
      evaluation.title = 'The model\'s estimate of the outcome, from -1 (lost) to +1 (won)';
      const bar = element('div', 'ema-evalbar');
      const fill = element('div', 'ema-evalfill');
      fill.style.width = `${Math.round(Math.max(0, Math.min(1, (value + 1) / 2)) * 100)}%`;
      bar.append(fill);
      evaluation.append(element('span', 'ema-evallabel', 'Eval'), bar,
        element('span', 'ema-evalnum', signed(value)));
      body.append(evaluation);
    }

    const recommended = recommendedAction(room);
    drawVerdict(body, advice, strategy, analysis, recommended);

    // Until the tab's strategy answers, the first model's probabilities
    const spread = new Map((ready ? analysis.rows : advice.actions.map((action) =>
      ({ action: action.action, share: action.probability }))).map((row) => [row.action, row]));
    const entries = advice.actions.map((action) => ({ action, row: spread.get(action.action) ?? null }));
    entries.sort((first, second) =>
      compareDescending(sortKey(first, recommended, searched), sortKey(second, recommended, searched)));

    const modelDiffers = searched && advice.best !== recommended;
    const tied = new Set(ready && analysis.kind === 'deep' ? analysis.tied ?? [] : []);
    const list = element('ol', `ema-actions${ready ? '' : ' ema-provisional'}`);
    for (const { action, row: entry } of entries) {
      const row = element('li', 'ema-action');
      const tips = [];
      if (action.action === recommended) {
        row.classList.add('ema-best');
      }
      if (action.veto) {
        row.classList.add('ema-vetoed');
        tips.push(`Ruled out: ${action.veto}`);
      }
      if (!entry) {
        row.classList.add('ema-unsearched');
        tips.push('Not searched: the search only looks at the model\'s likeliest choices');
      } else if (searched) {
        tips.push(scoreTip(analysis.kind, entry));
      }
      row.title = tips.join('\n');

      const bar = element('span', 'ema-bar');
      bar.style.width = `${((entry?.share ?? 0) * 100).toFixed(1)}%`;
      row.append(bar);
      // Floated first, so that a long label never pushes it to the next line
      const numbers = element('span', 'ema-nums');
      if (searched) {
        numbers.append(element('span', 'ema-score', typeof entry?.score === 'number' ? signed(entry.score) : ''));
      }
      numbers.append(element('span', 'ema-prob', entry ? `${Math.round(entry.share * 100)}%` : '–'));
      row.append(numbers);

      const label = element('span', 'ema-label');
      if (action.kind === 'switch') {
        label.append(element('span', 'ema-kind', '⇄'), document.createTextNode(action.label));
      } else {
        label.append(document.createTextNode(action.label));
      }
      row.append(label);
      if (action.terastallize) {
        row.append(typeChip(action.teraType, `Tera ${action.teraType ?? ''}`.trim(), 'ema-tera'));
      } else if (action.type) {
        row.append(typeChip(action.type, action.type));
      }
      row.append(element('span', 'ema-detail', action.detail));
      if (modelDiffers && action.action === advice.best) {
        const badge = element('span', 'ema-badge', 'model');
        badge.title = 'What the model alone would play';
        row.append(badge);
      }
      if (tied.has(action.action)) {
        const badge = element('span', 'ema-badge ema-badge-search', 'tie');
        badge.title = `MCTS can't separate it from the best (within ${analysis.tieMargin}): the one-turn score decides`;
        row.append(badge);
      }
      list.append(row);
    }
    body.append(list);

    for (const line of statusLines(strategy, analysis)) {
      body.append(element('div', 'ema-search', line));
    }
    if (room.chosen) {
      body.append(element('div', 'ema-chosen', `You chose: ${room.chosen}`));
    }
  }

  // The tab's choice first, then the others the way it ranks them: a search by score (what it chooses by), a model by
  // probability; last the choices a search didn't look at, by the model's probability
  function sortKey({ action, row }, recommended, byScore) {
    const share = row?.share ?? 0;
    const score = row?.score ?? -Infinity;
    return [action.action === recommended ? 1 : 0, row ? 1 : 0, byScore ? score : share, byScore ? share : score,
      action.probability];
  }

  // What to play, in words: the tab's choice, and why it beat the others
  function drawVerdict(body, advice, strategy, analysis, recommended) {
    const action = advice.actions.find((candidate) => candidate.action === recommended);
    if (!action) {
      return;
    }
    const ready = isReady(analysis);
    const running = !analysis || analysis.status === 'running';
    const verdict = element('div', `ema-verdict${running ? ' ema-verdict-provisional' : ''}`);
    const play = element('div', 'ema-verdict-play', running ? 'For now ' : 'Play ');
    play.append(element('strong', null, choiceName(action)));
    verdict.append(play);
    let reason = 'The model\'s pick: this tab could not run';
    if (ready) {
      reason = verdictReason(advice, analysis, recommended);
    } else if (running) {
      reason = strategy && strategy.kind !== 'model' ? 'The model\'s pick, until the search answers' : '';
    }
    if (reason) {
      verdict.append(element('div', 'ema-verdict-reason', reason));
    }
    body.append(verdict);
  }

  function choiceName(action) {
    if (action.kind === 'switch') {
      return `switch to ${action.label}`;
    }
    return action.terastallize ? `${action.label} + Tera ${action.teraType ?? ''}`.trim() : action.label;
  }

  function joinNames(names) {
    return names.length < 2 ? names.join('') : `${names.slice(0, -1).join(', ')} and ${names.at(-1)}`;
  }

  function verdictReason(advice, analysis, recommended) {
    const rows = analysis.rows ?? [];
    const best = rows.find((row) => row.action === recommended);
    if (!best) {
      return '';
    }
    const name = (row) => choiceName(advice.actions.find((action) => action.action === row.action) ?? { label: '?' });
    const runnerUp = (key) => rows
      .filter((row) => row.action !== recommended && typeof row[key] === 'number')
      .sort((first, second) => second[key] - first[key])[0];
    if (analysis.kind === 'deep') {
      const rivals = rows.filter((row) => row.action !== recommended && (analysis.tied ?? []).includes(row.action));
      if (rivals.length > 0) {
        const rival = rivals.sort((first, second) => (second.oneTurnScore ?? -Infinity) -
          (first.oneTurnScore ?? -Infinity))[0];
        const scores = typeof best.oneTurnScore === 'number' && typeof rival.oneTurnScore === 'number'
          ? ` (${signed(best.oneTurnScore)} vs ${signed(rival.oneTurnScore)})` : '';
        return `As good as ${joinNames(rivals.map(name))} many turns ahead, and the best of them one turn ` +
          `ahead${scores}`;
      }
      const next = runnerUp('score');
      return next
        ? `Best many turns ahead: ${signed(best.score)}, next ${name(next)} ${signed(next.score)}`
        : `The only choice MCTS scored: ${signed(best.score)}`;
    }
    if (analysis.kind === 'search') {
      const what = analysis.usesHistory ? 'Best answer to the opponent\'s earlier choices' : 'Best one turn ahead';
      const next = runnerUp('score');
      if (typeof best.score !== 'number') {
        return what;
      }
      return next ? `${what}: ${signed(best.score)}, next ${name(next)} ${signed(next.score)}`
        : `${what}: ${signed(best.score)}`;
    }
    return `The model's likeliest choice: ${Math.round(best.share * 100)}%`;
  }

  function compareDescending(first, second) {
    for (let i = 0; i < first.length; i++) {
      if (first[i] !== second[i]) {
        return second[i] - first[i];
      }
    }
    return 0;
  }

  function scoreTip(kind, entry) {
    const share = `${Math.round(entry.share * 100)}%`;
    const score = typeof entry.score === 'number' ? signed(entry.score) : 'no score';
    if (kind === 'deep') {
      const oneTurn = typeof entry.oneTurnScore === 'number' ? signed(entry.oneTurnScore) : 'no score';
      return `MCTS score ${score}, ${share} of its visits · one turn ahead: ${oneTurn}`;
    }
    return `Score one turn ahead ${score} · ${share} of the mix`;
  }

  function statusLines(strategy, analysis) {
    if (!strategy) {
      return [];
    }
    if (!analysis || analysis.status === 'running') {
      const searching = { deep: 'Looking many turns ahead', search: 'Looking one turn ahead' }[strategy.kind];
      return [searching ? `${searching}…` : 'Running the model…'];
    }
    if (!isReady(analysis)) {
      return analysis.message ? [`${strategy.label}: ${analysis.message}`] : [];
    }
    return [analysis.message, analysis.legend].filter(Boolean);
  }

  function signed(number) {
    return `${number >= 0 ? '+' : ''}${number.toFixed(2)}`;
  }

  function typeChip(type, text, extraClass) {
    const chip = element('span', `ema-type${extraClass ? ` ${extraClass}` : ''}`, text);
    chip.style.backgroundColor = TYPE_COLORS[type] ?? '#888';
    return chip;
  }

  function makeDraggable(root, handle) {
    handle.addEventListener('mousedown', (event) => {
      if (event.button !== 0 || event.target.closest('button')) {
        return;
      }
      event.preventDefault();
      const start = root.getBoundingClientRect();
      const offsetX = event.clientX - start.left;
      const offsetY = event.clientY - start.top;
      const move = (moveEvent) => {
        root.style.left = `${Math.max(0, Math.min(window.innerWidth - 60, moveEvent.clientX - offsetX))}px`;
        root.style.top = `${Math.max(0, Math.min(window.innerHeight - 30, moveEvent.clientY - offsetY))}px`;
        root.style.right = 'auto';
        root.style.bottom = 'auto';
      };
      const stop = () => {
        document.removeEventListener('mousemove', move);
        document.removeEventListener('mouseup', stop);
        const box = root.getBoundingClientRect();
        browser.storage.local.set({ panelPosition: { left: Math.round(box.left), top: Math.round(box.top) } });
      };
      document.addEventListener('mousemove', move);
      document.addEventListener('mouseup', stop);
    });
  }

  // ---- Showdown's buttons ----------------------------------------------------------------------------------------

  // Showdown redraws its controls (switch menu, move menu): the highlight is checked again on every tick
  function highlight(room) {
    const targets = room ? highlightTargets(room) : [];
    for (const node of highlighted) {
      if (!targets.includes(node)) {
        node.classList.remove(HIGHLIGHT_CLASS);
      }
    }
    for (const node of targets) {
      node.classList.add(HIGHLIGHT_CLASS);
    }
    highlighted = targets;
  }

  function highlightTargets(room) {
    const actionId = recommendedAction(room);
    const action = room.advice?.actions.find((candidate) => candidate.action === actionId);
    const roomElement = document.getElementById(`room-${room.roomId}`);
    if (!action || room.chosen || !roomElement) {
      return [];
    }
    const targets = [...roomElement.querySelectorAll(buttonSelector(action))];
    if (action.terastallize) {
      const tera = roomElement.querySelector(TERA_SELECTOR);
      if (tera) {
        targets.push(tera.closest('label') ?? tera);
      }
    }
    return targets;
  }

  // The choice's button in either client. "move 2": the classic client's chooseMove button of value 2, the new
  // client's "/move 2" one ("/move 2 terastallize" once its Tera box is ticked). "switch 3": the classic client's
  // chooseSwitch button of value 2 (it counts from 0), the new client's "/switch 3" one.
  function buttonSelector(action) {
    const [verb, position] = action.choice.split(' ');
    if (verb === 'switch') {
      return `button[name="chooseSwitch"][value="${Number(position) - 1}"], button[data-cmd="/switch ${position}"]`;
    }
    return `button[name="chooseMove"][value="${position}"], button[data-cmd="/move ${position}"], ` +
      `button[data-cmd^="/move ${position} "]`;
  }

  setInterval(render, TICK_MS);
})();
