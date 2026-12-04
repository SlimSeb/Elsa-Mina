#!/usr/bin/env node
/*
 * One-turn simulations for Gladion's search (search.py), on Showdown's own simulator.
 *
 *     node search_sim.js <pokemon-showdown clone>       (JSON lines on stdin / stdout)
 *
 * Request: {"id", "position", "ours": [choice...], "determinizations": D, "samples": S, "seed"}
 *   position: what our side knows (search.position_of): both sides' Pokémon (ours whole,
 *     theirs as revealed), side conditions, each side's pending Wish, field, turn.
 *   ours: our candidate actions, {"kind": "move", "move": id, "tera": bool} or
 *     {"kind": "switch", "name": name}.
 * Response: {"id", "determinizations": [{"theirs": [label...], "leaves": [[[leaf...] per
 *   their action] per our action]}]}, a leaf being {"lines": [...], "winner": side or null,
 *   "choices": ...} or null when Showdown refused one of the two choices. "lines" are the
 *   simulated turn as our side sees it: our |split| lines, the public ones of the others.
 *   "choices" is what we may do next (null once the battle ended): {"wait": true} when only
 *   the opponent has a forced switch to make, else {"wait": false, "moves": [id...],
 *   "tera": bool, "switches": [name...]} (no moves at a forced switch).
 *
 * Deeper search (search.py's depth 2): the same request plus "expand": [{"d", "a", "b", "s",
 *   "ours": [choice...]}...] plays one more decision after leaf [a][b][s] of determinization d
 *   (replayed from the same seeds, so it is the same leaf): `ours` against each of the
 *   opponent's actions there, with "ours" ignored (one row) when we only wait for the
 *   opponent's forced switch. The next decision is a full turn, or forced switches when a
 *   Pokémon fainted.
 * Response: {"id", "expansions": [expansion or null per item]}, an expansion being
 *   {"first": [line...], "wait": bool, "theirs": [label...], "leaves": [[[leaf...] per their
 *   action] per row]}: "first" the replayed leaf's lines (the client checks they match), and
 *   leaves without "choices". null when the leaf ended the battle or could not be replayed.
 *
 * Deep search (deep_search.py): "export": E adds "states": [state per determinization 0..E-1]
 *   to the response, each the built battle as plain data for the MCTS engine (tools/gladion/mcts),
 *   determinization d being the same guess as the one-turn search's d. E may exceed
 *   "determinizations": the extra ones are built and exported, not simulated. A state is
 *   {"us", "turn", "sides": {p1, p2}, "field"}: see exportState. Ids are Showdown's; the engine
 *   maps them and reports those it can't.
 *
 * A determinization is one guess of what we don't know: each revealed opponent Pokémon gets
 * a set from Showdown's gen 9 random battle generator (the one closest to what it revealed:
 * its revealed moves first, then the set's, its revealed ability, item and tera type), and
 * its unrevealed Pokémon are random battle sets of random species, never switched to (they
 * only keep the battle from ending early). The position is then written onto a fresh battle
 * (HP, status, boosts, PP, items, tera, a few volatiles and the protects in a row, Encore and Disable with their move and
 * turns left, Slow Start's turns, side conditions, a pending Wish, weather, terrain), after undoing what the battle's start did to the
 * leads (their switch-in abilities' boosts, volatiles and items used), and each pair of actions is played from that
 * state with its own random seed.
 */
'use strict';

const path = require('path');
const readline = require('readline');

const SHOWDOWN = process.argv[2] || process.env.SHOWDOWN;
const {Battle, Dex, Teams, toID} = require(path.join(SHOWDOWN, 'dist/sim'));
const {State} = require(path.join(SHOWDOWN, 'dist/sim/state'));

const FORMAT = 'gen9randombattle';
const DEX = Dex.forFormat(FORMAT);
const SET_ATTEMPTS = 12;
const STALL_COUNTER_MAX = 729;
const SLOW_START_TURNS = 5;
const BOOSTS = ['atk', 'def', 'spa', 'spd', 'spe', 'accuracy', 'evasion'];
const DEFAULT_TURNS = {weather: 5, terrain: 5, pseudo: 5, reflect: 5, lightscreen: 5, auroraveil: 5,
	tailwind: 4, safeguard: 5, mist: 5};

function seedOf(n) {
	return 'sodium,' + (n >>> 0).toString(16).padStart(32, '0');
}

/** The species a random battle set exists for: itself, its battle-only forme's base, or its base species. */
function setsSpecies(generator, speciesId) {
	const species = DEX.species.get(speciesId);
	const candidates = [species.id];
	if (species.battleOnly) candidates.push(...[].concat(species.battleOnly).map(toID));
	if (species.baseSpecies) candidates.push(toID(species.baseSpecies));
	return candidates.find(id => generator.randomSets[id]) || null;
}

function randomSet(generator, speciesId) {
	try {
		return generator.randomSet(speciesId, {}, false, false);
	} catch {
		return null;
	}
}

/** A full set for an opponent Pokémon, consistent with what it revealed. */
function guessSet(generator, mon) {
	const base = setsSpecies(generator, mon.species);
	const revealed = mon.moves.map(m => m.id);
	let best = null;
	let bestScore = -Infinity;
	for (let attempt = 0; base && attempt < SET_ATTEMPTS; attempt++) {
		const set = randomSet(generator, base);
		if (!set) break;
		const ids = set.moves.map(toID);
		let score = revealed.filter(id => ids.includes(id)).length;
		if (mon.ability && toID(set.ability) !== mon.ability) score -= 0.5;
		if (mon.teraType && toID(set.teraType) !== toID(mon.teraType)) score -= 0.25;
		if (score > bestScore) {
			best = set;
			bestScore = score;
		}
		if (score === revealed.length) break;
	}
	const moves = revealed.slice(0, 4);
	for (const move of best ? best.moves : []) {
		if (moves.length >= 4) break;
		if (!moves.includes(toID(move))) moves.push(toID(move));
	}
	return {
		name: mon.name,
		species: toID(best ? best.species : mon.species),
		level: mon.level,
		gender: mon.gender || (best && best.gender) || '',
		moves: moves.length ? moves : ['struggle'],
		ability: mon.ability || (best && best.ability) || 'No Ability',
		item: mon.item !== null && mon.item !== undefined ? mon.item : (best ? best.item : ''),
		teraType: mon.teraType || (best && best.teraType) || DEX.species.get(mon.species).types[0],
		evs: best ? best.evs : {hp: 85, atk: 85, def: 85, spa: 85, spd: 85, spe: 85},
		ivs: best ? best.ivs : {hp: 31, atk: 31, def: 31, spa: 31, spd: 31, spe: 31},
	};
}

/** Random battle sets of random species for the opponent's unrevealed Pokémon. */
function fillers(generator, count, taken) {
	const species = Object.keys(generator.randomSets).filter(id => !taken.has(id));
	const out = [];
	for (let i = 0; i < count && species.length; i++) {
		const id = species.splice(generator.random(species.length), 1)[0];
		const set = randomSet(generator, id);
		if (set) out.push({...set, species: toID(set.species), name: `Unrevealed ${i + 1}`});
	}
	return out;
}

function ourSet(mon) {
	return {
		name: mon.name, species: toID(mon.species), level: mon.level, gender: mon.gender || '',
		moves: mon.moves.map(m => m.id), ability: mon.ability || 'No Ability', item: mon.item || '',
		teraType: mon.teraType || DEX.species.get(mon.species).types[0],
		evs: {hp: 85, atk: 85, def: 85, spa: 85, spd: 85, spe: 85},
		ivs: {hp: 31, atk: 31, def: 31, spa: 31, spd: 31, spe: 31},
	};
}

// Sets name their species by id: Showdown renames a Pokémon whose name is its species
// ("Rotom-Wash") to its base species ("Rotom"), and our lines must keep the battle's names.

/** Actives first: a random battle has no team preview, its leads are the first Pokémon. */
function ordered(mons) {
	return [...mons.filter(m => m.active), ...mons.filter(m => !m.active)];
}

function effectState(battle, data) {
	return battle.initEffectState(data);
}

/** Writes what we know of one Pokémon onto the simulated one. */
function applyPokemon(battle, p, mon) {
	if (mon.forme && toID(p.species.name) !== mon.forme) {
		try {
			p.formeChange(mon.forme, null, true);
		} catch {
			// an unknown forme keeps the set's species
		}
	}
	if (mon.stats) {
		p.storedStats = {...p.storedStats, ...mon.stats};
	}
	if (mon.maxhp) {
		p.maxhp = p.baseMaxhp = mon.maxhp;
	}
	const hp = mon.hp !== undefined && mon.hp !== null ? mon.hp : Math.round(mon.hpFraction * p.maxhp);
	p.hp = Math.max(0, Math.min(p.maxhp, hp));
	if (mon.fainted || p.hp <= 0) {
		p.hp = 0;
		p.fainted = true;
		p.status = 'fnt';
		return;
	}
	if (p.hp === 0 && !mon.fainted) p.hp = 1;
	p.status = mon.status || '';
	p.statusState = effectState(battle, {id: p.status, target: p});
	if (p.status === 'slp') p.statusState.startTime = p.statusState.time = mon.sleepTurns || 2;
	if (p.status === 'tox') p.statusState.stage = mon.toxicStage || 1;
	// The battle's start switched the leads in: undo what their abilities and items did there (Intimidate,
	// Download, Booster Energy...), the position says what is true
	p.boosts = Object.fromEntries(BOOSTS.map(stat => [stat, 0]));
	p.volatiles = {};
	for (const [stat, value] of Object.entries(mon.boosts || {})) p.boosts[stat] = value;
	for (const slot of p.moveSlots) {
		const known = (mon.moves || []).find(m => m.id === slot.id);
		if (known && known.pp !== undefined && known.pp !== null) slot.pp = Math.max(0, Math.min(slot.maxpp, known.pp));
	}
	p.item = mon.item !== null && mon.item !== undefined ? mon.item : toID(p.set.item);
	if (mon.terastallized) {
		p.teraType = mon.terastallized;
		battle.actions.terastallize(p);
	}
	if (p.isActive) {
		p.activeTurns = p.activeMoveActions = mon.activeTurns || 0;
		for (const volatile of mon.volatiles || []) addVolatile(battle, p, volatile);
		if (p.ability === 'slowstart') {
			// 5 turns from its switch-in, not from the battle's start
			const counter = Math.max(0, SLOW_START_TURNS - p.activeTurns);
			if (counter) p.abilityState.counter = counter;
			else delete p.abilityState.counter;
		}
	}
}

function addVolatile(battle, p, volatile) {
	const id = volatile.id;
	const data = {id, target: p};
	if (id === 'substitute') data.hp = Math.floor(p.maxhp / 4);
	else if (id === 'leechseed') data.sourceSlot = p.side.foe.active[0] ? p.side.foe.active[0].getSlot() : 'p1a';
	else if (id === 'confusion') data.time = 2;
	else if (id === 'taunt' || id === 'yawn') data.duration = id === 'yawn' ? 2 : 3;
	else if (id === 'choicelock') data.move = volatile.move;
	else if (id === 'encore' || id === 'disable') {
		// Locked into (or kept from) one of its own moves for `turns` more ends of turn (search.move_locks)
		if (!volatile.move || !p.getMoveData(volatile.move)) return;
		data.move = volatile.move;
		data.duration = Math.max(1, volatile.turns || 1);
	}
	else if (id === 'stall') {
		// Protect-like moves used in a row: the next one succeeds 1 time in 3^count, and the counter lapses at the
		// end of this turn unless the Pokémon protects again (Showdown's stall condition)
		data.counter = Math.min(STALL_COUNTER_MAX, 3 ** Math.max(1, volatile.count || 1));
		data.duration = 1;
	} else if (!['focusenergy', 'saltcure'].includes(id)) return;
	p.volatiles[id] = effectState(battle, data);
}

function applySide(battle, side, desc) {
	for (const mon of desc.pokemon) {
		const p = side.pokemon.find(candidate => candidate.name === mon.name);
		if (p) applyPokemon(battle, p, mon);
	}
	side.pokemonLeft = side.pokemon.filter(p => !p.fainted).length;
	if (desc.teraUsed) for (const p of side.pokemon) p.canTerastallize = null;
	side.sideConditions = {};
	for (const [id, value] of Object.entries(desc.conditions || {})) {
		const state = effectState(battle, {id, target: side});
		if (id === 'spikes' || id === 'toxicspikes') state.layers = value;
		else if (DEFAULT_TURNS[id]) state.duration = Math.max(1, value);
		side.sideConditions[id] = state;
	}
	if (desc.wish) applyWish(side, desc.wish);
}

/**
 * A Wish pending in the active's slot (search.pending_wishes): Showdown's wish slot condition, which heals by half its
 * user's max HP once the turn count passes the turn it was used in (`turns` 1: at the end of this turn, 2: of the
 * next one), and makes another Wish fail until then.
 */
function applyWish(side, wish) {
	const active = side.active[0];
	if (!active) return;
	const wisher = side.pokemon.find(p => p.name === wish.wisher) || active;
	delete side.slotConditions[active.position].wish;
	side.addSlotCondition(active, 'wish', wisher);
	const state = side.slotConditions[active.position].wish;
	if (!state) return;
	// Its user was in this slot when it wished (the condition ends from there)
	state.sourceSlot = active.getSlot();
	const earlier = 2 - Math.min(2, Math.max(1, wish.turns || 1));
	state.startingTurn = (state.startingTurn - earlier + 256) % 256;
}

function applyField(battle, field) {
	const f = battle.field;
	f.weather = field.weather || '';
	f.weatherState = effectState(battle, {id: f.weather, duration: field.weatherTurns || undefined});
	f.terrain = field.terrain || '';
	f.terrainState = effectState(battle, {id: f.terrain, duration: field.terrainTurns || undefined});
	f.pseudoWeather = {};
	for (const [id, turns] of Object.entries(field.pseudo || {})) {
		f.pseudoWeather[id] = effectState(battle, {id, duration: turns || undefined});
	}
}

/** One determinization of the position, ready to play turns from. */
function build(position, seed) {
	const generator = Teams.getGenerator(FORMAT, seedOf(seed));
	const us = position.us;
	const them = us === 'p1' ? 'p2' : 'p1';
	const ours = position.sides[us];
	const theirs = position.sides[them];
	const guessed = ordered(theirs.pokemon).map(mon => guessSet(generator, mon));
	const taken = new Set(guessed.map(set => toID(set.species)));
	const teams = {
		[us]: ordered(ours.pokemon).map(ourSet),
		[them]: [...guessed, ...fillers(generator, Math.max(0, theirs.size - guessed.length), taken)],
	};
	const battle = new Battle({formatid: FORMAT, seed: seedOf(seed + 1)});
	battle.setPlayer('p1', {name: 'p1', team: teams.p1});
	battle.setPlayer('p2', {name: 'p2', team: teams.p2});
	battle.turn = position.turn;
	applySide(battle, battle[us], ours);
	applySide(battle, battle[them], theirs);
	applyField(battle, position.field || {});
	disableMoves(battle);
	battle.makeRequest('move');
	return battle;
}

/**
 * What Showdown's turn start (Battle.nextTurn) does before asking for choices, and the requests built here would
 * otherwise miss: the moves an active Pokémon can't select are marked disabled (Encore, Disable, Taunt, a choice
 * lock, Assault Vest...), so the opponent's actions and the choices Showdown accepts are the ones it really has.
 */
function disableMoves(battle) {
	for (const side of battle.sides) {
		for (const pokemon of side.active) {
			if (!pokemon || pokemon.fainted) continue;
			pokemon.maybeDisabled = false;
			for (const moveSlot of pokemon.moveSlots) {
				moveSlot.disabled = false;
				moveSlot.disabledSource = '';
			}
			battle.runEvent('DisableMove', pokemon);
			for (const moveSlot of pokemon.moveSlots) {
				battle.singleEvent('DisableMove', battle.dex.getActiveMove(moveSlot.id), null, pokemon);
			}
		}
	}
}

function ourChoice(battle, side, action) {
	if (action.kind === 'switch') {
		const index = battle[side].pokemon.findIndex(p => p.name === action.name);
		return index < 0 ? null : `switch ${index + 1}`;
	}
	return `move ${action.move}${action.tera ? ' terastallize' : ''}`;
}

/** The opponent's actions: its active's usable moves (and tera), its revealed Pokémon to switch to. */
function theirChoices(battle, side, revealed) {
	const request = battle[side].activeRequest;
	const out = [];
	if (!request || !request.active) return out;
	const active = request.active[0];
	active.moves.forEach((move, i) => {
		if (move.disabled) return;
		out.push({choice: `move ${i + 1}`, label: move.id});
		if (active.canTerastallize) out.push({choice: `move ${i + 1} terastallize`, label: `${move.id}+tera`});
	});
	if (!active.trapped) {
		battle[side].pokemon.forEach((p, i) => {
			if (!p.isActive && !p.fainted && revealed.has(p.name)) out.push({choice: `switch ${i + 1}`, label: p.name});
		});
	}
	return out;
}

/** The log as `side` sees it: its own |split| lines, the public ones of the others. */
function view(log, side) {
	const out = [];
	for (let i = 0; i < log.length; i++) {
		const line = log[i];
		if (line.startsWith('|split|')) {
			out.push(line.slice(7) === side ? log[i + 1] : log[i + 2]);
			i += 2;
		} else if (line !== '|' && !line.startsWith('|t:|')) {
			out.push(line);
		}
	}
	return out;
}

/** Whether `side` has a decision to make (a side waiting for the other's forced switch has not). */
function decides(battle, side) {
	const request = battle[side].activeRequest;
	return Boolean(request && !request.wait);
}

/** What our side may do at the next decision (see the header), null once the battle ended. */
function choicesOf(battle, side) {
	if (battle.ended) return null;
	if (!decides(battle, side)) return {wait: true};
	const request = battle[side].activeRequest;
	const bench = battle[side].pokemon.filter(p => !p.isActive && !p.fainted).map(p => p.name);
	if (request.forceSwitch) return {wait: false, moves: [], tera: false, switches: bench};
	const active = request.active[0];
	return {
		wait: false,
		moves: active.moves.filter(move => !move.disabled).map(move => move.id),
		tera: Boolean(active.canTerastallize),
		switches: active.trapped ? [] : bench,
	};
}

/**
 * The opponent's actions at a decision after the first turn: a forced switch to one of its revealed Pokémon (any
 * when none is left), a full turn's actions, or a single "wait" when only we decide.
 */
function theirReplies(battle, side, revealed) {
	if (!decides(battle, side)) return [{choice: null, label: 'wait'}];
	if (battle[side].activeRequest.forceSwitch) {
		const bench = battle[side].pokemon.map((p, i) => ({p, i})).filter(({p}) => !p.isActive && !p.fainted);
		const known = bench.filter(({p}) => revealed.has(p.name));
		return (known.length ? known : bench).map(({p, i}) => ({choice: `switch ${i + 1}`, label: p.name}));
	}
	return theirChoices(battle, side, revealed);
}

function turnSeed(seed, a, b, s) {
	return seed * 31 + a * 1009 + b * 97 + s;
}

function nextSeed(seed) {
	return ((seed >>> 0) * 7 + 104729) >>> 0;
}

/**
 * The battle after both sides' choices from `snapshot`, a null choice for a side that does not decide; null when
 * Showdown refused a choice.
 */
function playBattle(snapshot, us, them, mine, theirs, seed) {
	const battle = State.deserializeBattle(snapshot);
	battle.log = [];
	battle.sentLogPos = 0;
	battle.resetRNG(seedOf(seed));
	if (mine !== null && !battle.choose(us, mine)) return null;
	if (theirs !== null && !battle.choose(them, theirs)) return null;
	// Mid-turn switches (U-turn, Eject Button...) take the first Pokémon available
	for (let guard = 0; !battle.ended && battle.midTurn && battle.requestState === 'switch' && guard < 4; guard++) {
		for (const side of battle.sides) {
			if (side.activeRequest && !side.isChoiceDone()) side.autoChoose();
		}
		if (!battle.allChoicesDone()) break;
		battle.commitChoices();
	}
	return battle;
}

function leafOf(battle, us, them) {
	return {lines: view(battle.log, us), winner: battle.ended ? (battle.winner === us ? us : battle.winner ? them : 'tie') : null};
}

function play(snapshot, us, them, mine, theirs, seed) {
	const battle = playBattle(snapshot, us, them, mine, theirs, seed);
	return battle ? {...leafOf(battle, us, them), choices: choicesOf(battle, us)} : null;
}

/** Determinization d of the request: its battle, snapshot and the opponent's actions. */
function root(request, d, us, them, revealed) {
	const seed = (request.seed + 7919 * d) >>> 0;
	const battle = build(request.position, seed);
	return {seed, battle, snapshot: JSON.stringify(State.serializeBattle(battle)), theirs: theirChoices(battle, them, revealed)};
}

const STATS = ['atk', 'def', 'spa', 'spd', 'spe'];

/** One Pokémon of the built battle as plain data (see exportState). */
function exportPokemon(p, revealed) {
	const fainted = p.fainted || p.hp <= 0;
	const status = fainted ? '' : p.status;
	const asleep = status === 'slp' ? Math.max(0, (p.statusState.startTime || 0) - (p.statusState.time || 0)) : 0;
	return {
		name: p.name, species: p.species.id, level: p.level,
		types: [...p.types], baseTypes: [...p.species.types],
		hp: fainted ? 0 : p.hp, maxhp: p.maxhp,
		stats: Object.fromEntries(STATS.map(stat => [stat, p.storedStats[stat]])),
		moves: p.moveSlots.map(slot => ({id: slot.id, pp: slot.pp, maxpp: slot.maxpp})),
		item: p.item || '', ability: p.ability || '', baseAbility: p.baseAbility || '',
		teraType: toID(p.teraType), terastallized: Boolean(p.terastallized),
		status, sleepTurns: asleep, weightkg: p.species.weightkg,
		revealed, fainted,
	};
}

/** The active Pokémon's volatiles that matter to the engine, with what each one needs. */
function exportVolatiles(p) {
	return Object.entries(p.volatiles).map(([id, state]) => {
		const out = {id};
		if (state.duration !== undefined) out.duration = state.duration;
		if (state.move) out.move = toID(state.move);
		if (id === 'substitute') out.hp = state.hp;
		if (id === 'stall') out.count = Math.max(1, Math.round(Math.log(state.counter || 3) / Math.log(3)));
		if (state.bestStat) out.stat = state.bestStat;   // Protosynthesis, Quark Drive
		return out;
	}).concat(p.ability === 'slowstart' && p.abilityState.counter ? [{id: 'slowstart', duration: p.abilityState.counter}] : []);
}

function exportSide(side, revealed) {
	const active = side.active[0];
	const activeIndex = active && !active.fainted ? side.pokemon.indexOf(active) : -1;
	const conditions = {};
	for (const [id, state] of Object.entries(side.sideConditions)) {
		conditions[id] = state.layers !== undefined ? state.layers : (state.duration !== undefined ? state.duration : 1);
	}
	const wish = side.slotConditions[0] && side.slotConditions[0].wish;
	return {
		active: activeIndex,
		pokemon: side.pokemon.map(p => exportPokemon(p, revealed(p))),
		boosts: activeIndex < 0 ? {} : Object.fromEntries(BOOSTS.map(stat => [stat, active.boosts[stat] || 0])),
		volatiles: activeIndex < 0 ? [] : exportVolatiles(active),
		activeTurns: activeIndex < 0 ? 0 : active.activeMoveActions,
		toxicStage: activeIndex >= 0 && active.status === 'tox' ? (active.statusState.stage || 0) : 0,
		conditions,
		wish: wish ? {turns: side.battle.getOverflowedTurnCount() > wish.startingTurn ? 1 : 2, hp: Math.floor(wish.hp)} : null,
	};
}

/**
 * Determinization `battle` as the engine reads it: the side we play ("us"), the turn, each side's Pokémon in
 * Showdown's order (switch i is pokemon[i]) with its active's index (-1 when fainted), boosts, volatiles, turns
 * active and toxic stage, its side conditions (hazards by layers, timed ones by turns left, others 1), its pending
 * Wish ({"turns": ends of turn before it heals, "hp": how much} or null), and the
 * field (weather and terrain with turns left, 0 for no end; pseudo-weathers by turns left). "revealed" marks the
 * Pokémon the opponent has shown (all of ours): the engine never lets it switch to the others at the root.
 */
function exportState(battle, us, revealed) {
	const field = battle.field;
	const turnsOf = state => (state && state.duration) || 0;
	return {
		us, turn: battle.turn,
		sides: Object.fromEntries(battle.sides.map(side => [side.id, exportSide(side,
			p => side.id === us || revealed.has(p.name))])),
		field: {
			weather: field.weather || '', weatherTurns: turnsOf(field.weatherState),
			terrain: field.terrain || '', terrainTurns: turnsOf(field.terrainState),
			pseudo: Object.fromEntries(Object.entries(field.pseudoWeather).map(([id, state]) => [id, turnsOf(state)])),
		},
	};
}

function simulate(request) {
	const position = request.position;
	const us = position.us;
	const them = us === 'p1' ? 'p2' : 'p1';
	const revealed = new Set(position.sides[them].pokemon.map(mon => mon.name));
	if (request.expand) return {id: request.id, expansions: expandAll(request, us, them, revealed)};
	const determinizations = [];
	const states = [];
	const exports = request.export || 0;
	for (let d = request.determinizations; d < exports; d++) {
		states[d] = exportState(root(request, d, us, them, revealed).battle, us, revealed);
	}
	for (let d = 0; d < request.determinizations; d++) {
		const {seed, battle, snapshot, theirs} = root(request, d, us, them, revealed);
		if (d < exports) states[d] = exportState(battle, us, revealed);
		const leaves = request.ours.map((action, a) => {
			const mine = ourChoice(battle, us, action);
			return theirs.map((their, b) => {
				if (!mine) return Array(request.samples).fill(null);
				const out = [];
				for (let s = 0; s < request.samples; s++) {
					try {
						out.push(play(snapshot, us, them, mine, their.choice, turnSeed(seed, a, b, s)));
					} catch (error) {
						out.push(null);
					}
				}
				return out;
			});
		});
		determinizations.push({theirs: theirs.map(t => t.label), leaves});
	}
	return exports ? {id: request.id, determinizations, states} : {id: request.id, determinizations};
}

function expandAll(request, us, them, revealed) {
	const roots = new Map();
	return request.expand.map(item => {
		try {
			if (!roots.has(item.d)) roots.set(item.d, root(request, item.d, us, them, revealed));
			return expand(request, roots.get(item.d), item, us, them, revealed);
		} catch (error) {
			return null;
		}
	});
}

/** One more decision after leaf [a][b][s] of a determinization (see the header). */
function expand(request, start, item, us, them, revealed) {
	const mine = ourChoice(start.battle, us, request.ours[item.a]);
	const their = start.theirs[item.b];
	if (!mine || !their) return null;
	const first = turnSeed(start.seed, item.a, item.b, item.s);
	const leaf = playBattle(start.snapshot, us, them, mine, their.choice, first);
	if (!leaf || leaf.ended) return null;
	const wait = !decides(leaf, us);
	if (!wait && !(item.ours || []).length) return null;
	const snapshot = JSON.stringify(State.serializeBattle(leaf));
	const rows = wait ? [{choice: null}] : item.ours.map(action => ({choice: ourChoice(leaf, us, action)}));
	const replies = theirReplies(leaf, them, revealed);
	if (!replies.length) return null;
	const seed = nextSeed(first);
	const leaves = rows.map((row, r) => replies.map((reply, c) => {
		const out = [];
		for (let s = 0; s < request.samples; s++) {
			if (!wait && !row.choice) {
				out.push(null);
				continue;
			}
			try {
				const battle = playBattle(snapshot, us, them, row.choice, reply.choice, turnSeed(seed, r, c, s));
				out.push(battle ? leafOf(battle, us, them) : null);
			} catch (error) {
				out.push(null);
			}
		}
		return out;
	}));
	return {first: view(leaf.log, us), wait, theirs: replies.map(reply => reply.label), leaves};
}

const input = readline.createInterface({input: process.stdin});
input.on('line', line => {
	let request;
	try {
		request = JSON.parse(line);
		process.stdout.write(JSON.stringify(simulate(request)) + '\n');
	} catch (error) {
		process.stdout.write(JSON.stringify({id: request ? request.id : null, error: String(error && error.stack || error)}) + '\n');
	}
});
