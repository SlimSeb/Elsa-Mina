// Showdown's data and team validator, for showdown.py.
//   node showdown.js <checkout> dex <format>       prints the dex the Python side needs
//   node showdown.js <checkout> validate <format>  reads a JSON array of teams on stdin, prints each one's problems
'use strict';
const path = require('path');
const fs = require('fs');

const [checkout, command, formatName] = process.argv.slice(2);
const {Dex} = require(path.join(path.resolve(checkout), 'dist', 'sim', 'dex.js'));
const format = Dex.formats.get(formatName);
if (!format.exists) throw new Error(`unknown format ${formatName}`);

/** The IVs a species that only exists from one event must have: null when any are legal. */
function eventIvs(dex, species) {
	const learnset = dex.species.getLearnsetData(species.id);
	return learnset.eventOnly && learnset.eventData?.length === 1 ? learnset.eventData[0].ivs || null : null;
}

function dumpDex() {
	const dex = Dex.forFormat(format);
	const rules = dex.formats.getRuleTable(format);
	const banned = (kind, id) => rules.isBanned(`${kind}:${id}`);
	const sameInBattle = (one, other) => ['baseStats', 'types', 'abilities']
		.every(key => JSON.stringify(one[key]) === JSON.stringify(other[key]));

	const species = {};
	for (const entry of dex.species.all()) {
		if (!entry.exists || entry.num <= 0) continue;
		const base = dex.species.get(entry.baseSpecies);
		species[entry.id] = {
			name: entry.name,
			num: entry.num,
			// formes that only look different (Keldeo-Resolute, Maushold-Four) count as their base
			canonical: sameInBattle(entry, base) ? base.name : entry.name,
			base: base.name,
			abilities: Object.values(entry.abilities).map(ability => dex.abilities.get(ability).id),
			banned: rules.isBannedSpecies(entry),
			eventIvs: eventIvs(dex, entry),
			// what a set of this species can hold: the generator's legality masks
			moves: [...dex.species.getMovePool(entry.id)],
			requiredItems: (entry.requiredItems || []).map(item => dex.items.get(item).id),
			requiredTera: entry.requiredTeraType ? dex.toID(entry.requiredTeraType) : null,
		};
		for (const cosmetic of entry.cosmeticFormes || []) {
			const id = dex.toID(cosmetic);
			species[id] = {...species[entry.id], name: cosmetic};
		}
	}
	const moves = {};
	for (const move of dex.moves.all()) {
		if (!move.exists) continue;
		const usesOwnAttack = move.category !== 'Status' && !move.overrideOffensivePokemon && !move.damage && !move.ohko;
		const stat = move.overrideOffensiveStat || (move.category === 'Physical' ? 'atk' : 'spa');
		moves[move.id] = {
			name: move.name, category: move.category, attackStat: usesOwnAttack ? stat : null,
			banned: banned('move', move.id),
		};
	}
	const items = {};
	for (const item of dex.items.all()) {
		if (item.exists) items[item.id] = {name: item.name, banned: banned('item', item.id), choice: !!item.isChoice};
	}
	const abilities = {};
	for (const ability of dex.abilities.all()) {
		if (ability.exists) abilities[ability.id] = {name: ability.name, banned: banned('ability', ability.id)};
	}
	const natures = {};
	for (const nature of dex.natures.all()) natures[nature.id] = {name: nature.name, plus: nature.plus, minus: nature.minus};
	return {species, moves, items, abilities, natures};
}

function validateAll() {
	const {TeamValidator} = require(path.join(path.resolve(checkout), 'dist', 'sim', 'team-validator.js'));
	const validator = TeamValidator.get(format);
	return JSON.parse(fs.readFileSync(0, 'utf8')).map(team => validator.validateTeam(team) || []);
}

process.stdout.write(JSON.stringify(command === 'dex' ? dumpDex() : validateAll()));
