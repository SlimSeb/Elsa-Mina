//! search_sim.js's exported determinization -> poke-engine's `State`.
//!
//! Every id is checked: poke-engine's enums turn an id they don't know into their default (no item,
//! no ability...) without a word, so an unknown id is an error here, never a guess. What poke-engine
//! can't represent (Gravity, Magic Room...) is an error too. Light Clay, which it lacks, is added
//! by light_clay.rs.

use crate::light_clay::LIGHT_CLAY;
use crate::protocol::{Action, ExportedField, ExportedPokemon, ExportedSide, ExportedState, ExportedVolatile};
use poke_engine::choices::{Choices, MOVES};
use poke_engine::engine::abilities::Abilities;
use poke_engine::engine::items::Items;
use poke_engine::engine::state::{MoveChoice, PokemonVolatileStatus, Terrain, Weather};
use poke_engine::pokemon::PokemonName;
use poke_engine::state::{
    LastUsedMove, Move, Pokemon, PokemonIndex, PokemonMoveIndex, PokemonMoves, PokemonStatus, PokemonType, Side,
    SidePokemon, State, StateTerrain, StateTrickRoom, StateWeather,
};
use std::fmt::Debug;
use std::str::FromStr;

const POKEMON_INDICES: [PokemonIndex; 6] = [
    PokemonIndex::P0,
    PokemonIndex::P1,
    PokemonIndex::P2,
    PokemonIndex::P3,
    PokemonIndex::P4,
    PokemonIndex::P5,
];
const MOVE_INDICES: [PokemonMoveIndex; 4] =
    [PokemonMoveIndex::M0, PokemonMoveIndex::M1, PokemonMoveIndex::M2, PokemonMoveIndex::M3];
const TERA_SUFFIX: &str = "+tera";

/// A built determinization: the engine's state (our side is side one), our candidates as root
/// options (None for one the engine can't play here), and the opponent's root options with their
/// labels as search_sim.js names its actions (a move id, "+tera", a Pokémon's name).
pub struct Built {
    pub state: State,
    pub ours: Vec<Option<MoveChoice>>,
    pub theirs: Vec<MoveChoice>,
    pub their_labels: Vec<String>,
}

/// `id` as one of poke-engine's enums, or an error naming it when the enum doesn't know it (its
/// `from_str` returns `default` for anything it doesn't know).
fn known<T: FromStr + PartialEq + Debug>(kind: &str, id: &str, default: T) -> Result<T, String> {
    match T::from_str(id) {
        Ok(value) if value != default || id.eq_ignore_ascii_case(&format!("{:?}", default)) => Ok(value),
        _ => Err(format!("unknown {}: {}", kind, id)),
    }
}

fn pokemon_type(id: &str) -> Result<PokemonType, String> {
    if id == "???" || id.is_empty() {
        return Ok(PokemonType::TYPELESS);
    }
    known("type", id, PokemonType::TYPELESS)
}

fn types(ids: &[String]) -> Result<(PokemonType, PokemonType), String> {
    let first = pokemon_type(ids.first().map(String::as_str).unwrap_or(""))?;
    let second = pokemon_type(ids.get(1).map(String::as_str).unwrap_or(""))?;
    Ok((first, second))
}

fn status(id: &str) -> Result<PokemonStatus, String> {
    Ok(match id {
        "" => PokemonStatus::NONE,
        "brn" => PokemonStatus::BURN,
        "par" => PokemonStatus::PARALYZE,
        "slp" => PokemonStatus::SLEEP,
        "frz" => PokemonStatus::FREEZE,
        "psn" => PokemonStatus::POISON,
        "tox" => PokemonStatus::TOXIC,
        _ => return Err(format!("unknown status: {}", id)),
    })
}

fn ability(id: &str) -> Result<Abilities, String> {
    match id {
        "" | "noability" => Ok(Abilities::NONE),
        _ => known("ability", id, Abilities::NONE),
    }
}

fn item(id: &str) -> Result<Items, String> {
    match id {
        "" => Ok(Items::NONE),
        "lightclay" => Ok(LIGHT_CLAY),
        _ => known("item", id, Items::UNKNOWNITEM),
    }
}

fn stat(mon: &ExportedPokemon, name: &str) -> Result<i16, String> {
    mon.stats.get(name).copied().ok_or_else(|| format!("{} has no {} stat", mon.name, name))
}

fn engine_move(id: &str, pp: i32) -> Result<Move, String> {
    let choice_id = known("move", id, Choices::NONE)?;
    let choice = MOVES.get(&choice_id).ok_or_else(|| format!("move without data: {}", id))?;
    Ok(Move { id: choice_id, disabled: false, pp: pp.clamp(0, i8::MAX as i32) as i8, choice: choice.clone() })
}

/// An empty move slot: never selectable.
fn no_move() -> Move {
    Move { disabled: true, pp: 0, ..Move::default() }
}

fn pokemon(mon: &ExportedPokemon) -> Result<Pokemon, String> {
    if mon.moves.len() > 4 {
        return Err(format!("{} has {} moves", mon.name, mon.moves.len()));
    }
    let mut slots: Vec<Move> = Vec::with_capacity(4);
    for exported in &mon.moves {
        slots.push(engine_move(&exported.id, exported.pp)?);
    }
    while slots.len() < 4 {
        slots.push(no_move());
    }
    let mut slots = slots.into_iter();
    let moves = PokemonMoves {
        m0: slots.next().unwrap(),
        m1: slots.next().unwrap(),
        m2: slots.next().unwrap(),
        m3: slots.next().unwrap(),
    };
    let current_types = types(&mon.types)?;
    let base_types = if mon.base_types.is_empty() { current_types } else { types(&mon.base_types)? };
    let fainted = mon.fainted || mon.hp <= 0;
    let pokemon_status = if fainted { PokemonStatus::NONE } else { status(&mon.status)? };
    Ok(Pokemon {
        id: known("species", &mon.species, PokemonName::NONE)?,
        level: mon.level,
        types: current_types,
        base_types,
        hp: if fainted { 0 } else { mon.hp.clamp(1, mon.maxhp.max(1)) },
        maxhp: mon.maxhp.max(1),
        ability: ability(&mon.ability)?,
        base_ability: ability(if mon.base_ability.is_empty() { &mon.ability } else { &mon.base_ability })?,
        item: item(&mon.item)?,
        attack: stat(mon, "atk")?,
        defense: stat(mon, "def")?,
        special_attack: stat(mon, "spa")?,
        special_defense: stat(mon, "spd")?,
        speed: stat(mon, "spe")?,
        status: pokemon_status,
        sleep_turns: if pokemon_status == PokemonStatus::SLEEP { mon.sleep_turns.clamp(0, 3) } else { 0 },
        rest_turns: 0,
        weight_kg: if mon.weightkg > 0.0 { mon.weightkg } else { 1.0 },
        terastallized: mon.terastallized,
        tera_type: if mon.tera_type.is_empty() { current_types.0 } else { pokemon_type(&mon.tera_type)? },
        moves,
        ..Pokemon::default()
    })
}

/// A slot past the side's last Pokémon: fainted, so never switched to.
fn empty_slot() -> Pokemon {
    Pokemon { hp: 0, maxhp: 1, ..Pokemon::default() }
}

fn move_index(mon: &ExportedPokemon, id: &str) -> Option<PokemonMoveIndex> {
    mon.moves.iter().position(|m| m.id == id).map(|i| MOVE_INDICES[i])
}

/// Turns left (Showdown's effect duration) as poke-engine's counter of turns elapsed, which ends the
/// effect when it reaches `last`.
fn elapsed(duration: Option<i32>, full: i32, last: i32) -> i8 {
    (full - duration.unwrap_or(full)).clamp(0, last) as i8
}

/// Protosynthesis or Quark Drive raising its stat, as poke-engine names them.
fn boosted_stat(volatile: &ExportedVolatile) -> Result<PokemonVolatileStatus, String> {
    let stat = volatile.stat.as_deref().unwrap_or("");
    let name = format!("{}{}", volatile.id, stat).to_uppercase();
    match ["atk", "def", "spa", "spd", "spe"].contains(&stat) {
        true => known("volatile", &name, PokemonVolatileStatus::NONE),
        false => Err(format!("{} without its stat", volatile.id)),
    }
}

fn apply_volatile(side: &mut Side, active: &ExportedPokemon, volatile: &ExportedVolatile) -> Result<(), String> {
    let locked_move = || {
        volatile
            .move_id
            .as_deref()
            .and_then(|id| move_index(active, id))
            .ok_or_else(|| format!("{} without a move of {}", volatile.id, active.name))
    };
    match volatile.id.as_str() {
        "substitute" => {
            side.volatile_statuses.insert(PokemonVolatileStatus::SUBSTITUTE);
            side.substitute_health = volatile.hp.unwrap_or(active.maxhp / 4);
        }
        "leechseed" => side.volatile_statuses.insert(PokemonVolatileStatus::LEECHSEED),
        "confusion" => side.volatile_statuses.insert(PokemonVolatileStatus::CONFUSION),
        "focusenergy" => side.volatile_statuses.insert(PokemonVolatileStatus::FOCUSENERGY),
        "saltcure" => side.volatile_statuses.insert(PokemonVolatileStatus::SALTCURE),
        "taunt" => {
            side.volatile_statuses.insert(PokemonVolatileStatus::TAUNT);
            side.volatile_status_durations.taunt = elapsed(volatile.duration, 3, 2);
        }
        "yawn" => {
            side.volatile_statuses.insert(PokemonVolatileStatus::YAWN);
            side.volatile_status_durations.yawn = elapsed(volatile.duration, 2, 1);
        }
        "encore" => {
            // Locked into its last move: poke-engine reads it from last_used_move
            side.last_used_move = LastUsedMove::Move(locked_move()?);
            side.volatile_statuses.insert(PokemonVolatileStatus::ENCORE);
            side.volatile_status_durations.encore = elapsed(volatile.duration, 3, 2);
        }
        "disable" => {
            // poke-engine has no turns for it: the move stays disabled until the Pokémon leaves
            let index = locked_move()?;
            side.volatile_statuses.insert(PokemonVolatileStatus::DISABLE);
            side.get_active().moves[&index].disabled = true;
        }
        "choicelock" => {
            // poke-engine's choice lock: the other moves disabled
            let index = locked_move()?;
            for other in MOVE_INDICES {
                if other != index {
                    side.get_active().moves[&other].disabled = true;
                }
            }
        }
        "stall" => side.side_conditions.protect = volatile.count.unwrap_or(1).clamp(0, 8) as i8,
        "slowstart" => {
            // both count its turns left down
            side.volatile_statuses.insert(PokemonVolatileStatus::SLOWSTART);
            side.volatile_status_durations.slowstart = volatile.duration.unwrap_or(5).clamp(1, 6) as i8;
        }
        "protosynthesis" | "quarkdrive" => side.volatile_statuses.insert(boosted_stat(volatile)?),
        other => return Err(format!("unknown volatile: {}", other)),
    }
    Ok(())
}

fn apply_condition(side: &mut Side, id: &str, value: i32) -> Result<(), String> {
    let value = value.clamp(0, i8::MAX as i32) as i8;
    let conditions = &mut side.side_conditions;
    match id {
        "spikes" => conditions.spikes = value,
        "toxicspikes" => conditions.toxic_spikes = value,
        "stealthrock" => conditions.stealth_rock = 1,
        "stickyweb" => conditions.sticky_web = 1,
        "reflect" => conditions.reflect = value,
        "lightscreen" => conditions.light_screen = value,
        "auroraveil" => conditions.aurora_veil = value,
        "tailwind" => conditions.tailwind = value,
        "safeguard" => conditions.safeguard = value,
        "mist" => conditions.mist = value,
        "luckychant" => conditions.lucky_chant = value,
        other => return Err(format!("unknown side condition: {}", other)),
    }
    Ok(())
}

fn boost(side: &ExportedSide, stat: &str) -> i8 {
    side.boosts.get(stat).copied().unwrap_or(0).clamp(-6, 6)
}

fn side(exported: &ExportedSide, who: &str) -> Result<Side, String> {
    if exported.pokemon.is_empty() || exported.pokemon.len() > 6 {
        return Err(format!("{} has {} Pokémon", who, exported.pokemon.len()));
    }
    let active = usize::try_from(exported.active)
        .ok()
        .filter(|&i| i < exported.pokemon.len())
        .ok_or_else(|| format!("{} has no active Pokémon", who))?;
    let mut team = [empty_slot(), empty_slot(), empty_slot(), empty_slot(), empty_slot(), empty_slot()];
    for (slot, mon) in team.iter_mut().zip(&exported.pokemon) {
        *slot = pokemon(mon)?;
    }
    let mut built = Side {
        active_index: POKEMON_INDICES[active],
        pokemon: SidePokemon { pkmn: team },
        attack_boost: boost(exported, "atk"),
        defense_boost: boost(exported, "def"),
        special_attack_boost: boost(exported, "spa"),
        special_defense_boost: boost(exported, "spd"),
        speed_boost: boost(exported, "spe"),
        accuracy_boost: boost(exported, "accuracy"),
        evasion_boost: boost(exported, "evasion"),
        ..Side::default()
    };
    let active_mon = &exported.pokemon[active];
    // Fake Out and First Impression only work on the first turn: once it has moved, mark that
    // move as the last one used (an encore below says which move it really was)
    built.last_used_move = if exported.active_turns <= 0 {
        LastUsedMove::Switch(POKEMON_INDICES[active])
    } else {
        ["fakeout", "firstimpression"]
            .iter()
            .find_map(|id| move_index(active_mon, id))
            .map(LastUsedMove::Move)
            .unwrap_or(LastUsedMove::None)
    };
    for volatile in &exported.volatiles {
        apply_volatile(&mut built, active_mon, volatile)?;
    }
    if built.get_active_immutable().status == PokemonStatus::TOXIC {
        built.side_conditions.toxic_count = exported.toxic_stage.clamp(0, 15);
    }
    for (id, value) in &exported.conditions {
        apply_condition(&mut built, id, *value)?;
    }
    if let Some(wish) = &exported.wish {
        // both count the ends of turn left: poke-engine heals when its counter is 1 at the end of a turn
        built.wish = (wish.turns.clamp(1, 2), wish.hp.max(0));
    }
    Ok(built)
}

fn weather(field: &ExportedField) -> Result<StateWeather, String> {
    let weather_type = match field.weather.as_str() {
        "" => Weather::NONE,
        "sunnyday" => Weather::SUN,
        "raindance" => Weather::RAIN,
        "sandstorm" => Weather::SAND,
        "hail" => Weather::HAIL,
        "snowscape" | "snow" => Weather::SNOW,
        "desolateland" => Weather::HARSHSUN,
        "primordialsea" => Weather::HEAVYRAIN,
        "deltastream" => Weather::DELTASTREAM,
        other => return Err(format!("unknown weather: {}", other)),
    };
    // poke-engine counts down only positive turns: -1 never ends, as Showdown's weather without a duration
    let turns_remaining = if field.weather_turns > 0 { field.weather_turns.min(i8::MAX as i32) as i8 } else { -1 };
    Ok(StateWeather { weather_type, turns_remaining })
}

fn terrain(field: &ExportedField) -> Result<StateTerrain, String> {
    let terrain_type = match field.terrain.as_str() {
        "" => Terrain::NONE,
        "electricterrain" => Terrain::ELECTRICTERRAIN,
        "grassyterrain" => Terrain::GRASSYTERRAIN,
        "mistyterrain" => Terrain::MISTYTERRAIN,
        "psychicterrain" => Terrain::PSYCHICTERRAIN,
        other => return Err(format!("unknown terrain: {}", other)),
    };
    Ok(StateTerrain { terrain_type, turns_remaining: field.terrain_turns.clamp(0, i8::MAX as i32) as i8 })
}

fn trick_room(field: &ExportedField) -> Result<StateTrickRoom, String> {
    let mut trick_room = StateTrickRoom { active: false, turns_remaining: 0 };
    for (id, turns) in &field.pseudo {
        match id.as_str() {
            "trickroom" => {
                trick_room.active = true;
                trick_room.turns_remaining = (*turns).clamp(0, i8::MAX as i32) as i8;
            }
            other => return Err(format!("unsupported pseudo-weather: {}", other)),
        }
    }
    Ok(trick_room)
}

/// The label search_sim.js gives the opponent's action `choice`.
fn label(side: &ExportedSide, choice: &MoveChoice) -> String {
    let active = &side.pokemon[side.active as usize];
    let move_id = |index: &PokemonMoveIndex| active.moves[*index as usize].id.clone();
    match choice {
        MoveChoice::Move(index) => move_id(index),
        MoveChoice::MoveTera(index) => format!("{}{}", move_id(index), TERA_SUFFIX),
        MoveChoice::MoveMega(index) => format!("{}+mega", move_id(index)),
        MoveChoice::Switch(index) => side.pokemon[*index as usize].name.clone(),
        MoveChoice::TeamPreview(..) => "teampreview".to_string(),
        MoveChoice::None => "none".to_string(),
    }
}

/// Our candidate `action` as a root option, when the engine allows it here.
fn our_option(side: &ExportedSide, action: &Action, allowed: &[MoveChoice]) -> Option<MoveChoice> {
    let choice = match action {
        Action::Switch { name } => {
            MoveChoice::Switch(POKEMON_INDICES[side.pokemon.iter().position(|mon| &mon.name == name)?])
        }
        Action::Move { move_id, tera } => {
            let index = move_index(&side.pokemon[side.active as usize], move_id)?;
            if *tera { MoveChoice::MoveTera(index) } else { MoveChoice::Move(index) }
        }
    };
    allowed.contains(&choice).then_some(choice)
}

/// The engine's state of `exported`, our candidates and the opponent's options at the root (see
/// Built). The opponent never switches to a Pokémon it hasn't revealed at the root, as in
/// search_sim.js, unless it has nothing else; deeper, the engine may.
pub fn build(exported: &ExportedState, candidates: &[Action]) -> Result<Built, String> {
    let them = if exported.us == "p1" { "p2" } else { "p1" };
    let ours = exported.sides.get(&exported.us).ok_or("no side for us")?;
    let theirs = exported.sides.get(them).ok_or("no side for the opponent")?;
    let mut state = State {
        side_one: side(ours, "our side")?,
        side_two: side(theirs, "the opponent")?,
        weather: weather(&exported.field)?,
        terrain: terrain(&exported.field)?,
        trick_room: trick_room(&exported.field)?,
        ..State::default()
    };
    state.set_conditional_mechanics();
    if state.side_one.volatile_statuses.contains(&PokemonVolatileStatus::ENCORE)
        || state.side_two.volatile_statuses.contains(&PokemonVolatileStatus::ENCORE)
    {
        state.use_last_used_move = true;
    }
    let (our_allowed, their_allowed) = state.root_get_all_options();
    let our_options = candidates.iter().map(|action| our_option(ours, action, &our_allowed)).collect();
    let revealed: Vec<MoveChoice> = their_allowed
        .iter()
        .copied()
        .filter(|choice| match choice {
            MoveChoice::Switch(index) => theirs.pokemon.get(*index as usize).is_some_and(|mon| mon.revealed),
            _ => true,
        })
        .collect();
    // with nothing else left (every move kept from it), switching to an unrevealed Pokémon is its choice
    let their_options = if revealed.is_empty() { their_allowed } else { revealed };
    let their_labels = their_options.iter().map(|choice| label(theirs, choice)).collect();
    Ok(Built { state, ours: our_options, theirs: their_options, their_labels })
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::fixtures::{exported, moves, state};
    use serde_json::json;

    fn built(value: serde_json::Value, candidates: &[Action]) -> Result<Built, String> {
        build(&state(value), candidates)
    }

    #[test]
    fn maps_each_pokemon_with_its_ids_stats_and_moves() {
        let built = built(exported(), &moves(&["earthquake"])).unwrap();
        let garchomp = built.state.side_one.get_active_immutable();
        assert_eq!(garchomp.id, PokemonName::GARCHOMP);
        assert_eq!(garchomp.types, (PokemonType::DRAGON, PokemonType::GROUND));
        assert_eq!((garchomp.item, garchomp.ability), (Items::LIFEORB, Abilities::ROUGHSKIN));
        assert_eq!((garchomp.attack, garchomp.speed, garchomp.hp), (200, 190, 250));
        assert_eq!(garchomp.moves.m0.id, Choices::EARTHQUAKE);
        assert_eq!(garchomp.moves.m0.pp, 16);
        assert_eq!(built.state.side_two.side_conditions.stealth_rock, 1);
        // past the two Pokémon, slots are empty and fainted
        assert_eq!(built.state.side_one.pokemon.pkmn[2].hp, 0);
    }

    #[test]
    fn reports_an_id_the_engine_does_not_know_instead_of_guessing() {
        let mut value = exported();
        value["sides"]["p1"]["pokemon"][0]["item"] = json!("scopelens");
        assert_eq!(built(value, &[]).err().unwrap(), "unknown item: scopelens");
        let mut value = exported();
        value["sides"]["p2"]["pokemon"][1]["moves"][0]["id"] = json!("notamove");
        assert_eq!(built(value, &[]).err().unwrap(), "unknown move: notamove");
        let mut value = exported();
        value["field"]["pseudo"] = json!({"gravity": 3});
        assert_eq!(built(value, &[]).err().unwrap(), "unsupported pseudo-weather: gravity");
    }

    #[test]
    fn light_clay_is_the_item_that_stands_for_it() {
        let mut value = exported();
        value["sides"]["p2"]["pokemon"][1]["item"] = json!("lightclay");
        assert_eq!(built(value, &[]).unwrap().state.side_two.pokemon.pkmn[1].item, LIGHT_CLAY);
    }

    #[test]
    fn no_item_and_no_ability_are_not_unknown() {
        let mut value = exported();
        value["sides"]["p1"]["pokemon"][0]["item"] = json!("");
        value["sides"]["p1"]["pokemon"][0]["ability"] = json!("noability");
        let built = built(value, &[]).unwrap();
        let garchomp = built.state.side_one.get_active_immutable();
        assert_eq!((garchomp.item, garchomp.ability), (Items::NONE, Abilities::NONE));
    }

    #[test]
    fn turns_left_become_the_engine_counters_of_turns_elapsed() {
        let mut value = exported();
        value["sides"]["p2"]["volatiles"] = json!([
            {"id": "encore", "move": "voltswitch", "duration": 2},
            {"id": "taunt", "duration": 1},
            {"id": "yawn", "duration": 2},
        ]);
        let built = built(value, &[]).unwrap();
        let rotom = &built.state.side_two;
        assert!(rotom.volatile_statuses.contains(&PokemonVolatileStatus::ENCORE));
        assert_eq!(rotom.last_used_move, LastUsedMove::Move(PokemonMoveIndex::M2));
        assert_eq!(rotom.volatile_status_durations.encore, 1);
        assert_eq!(rotom.volatile_status_durations.taunt, 2);
        assert_eq!(rotom.volatile_status_durations.yawn, 0);
        assert!(built.state.use_last_used_move);
        // encored into Volt Switch: its only option is that move, with or without tera
        assert!(built.their_labels.iter().all(|label| label.starts_with("voltswitch")));
    }

    #[test]
    fn a_choice_lock_and_disable_keep_moves_from_being_selected() {
        let mut value = exported();
        value["sides"]["p1"]["volatiles"] = json!([{"id": "choicelock", "move": "outrage"}]);
        value["sides"]["p2"]["volatiles"] = json!([{"id": "disable", "move": "hydropump", "duration": 4}]);
        let built = built(value, &moves(&["earthquake", "outrage"])).unwrap();
        assert_eq!(built.ours, vec![None, Some(MoveChoice::Move(PokemonMoveIndex::M1))]);
        assert!(!built.their_labels.contains(&"hydropump".to_string()));
        assert!(built.their_labels.contains(&"willowisp".to_string()));
    }

    #[test]
    fn the_protects_in_a_row_and_a_substitute_carry_over() {
        let mut value = exported();
        value["sides"]["p1"]["volatiles"] = json!([{"id": "stall", "count": 2}, {"id": "substitute", "hp": 62}]);
        let built = built(value, &[]).unwrap();
        assert_eq!(built.state.side_one.side_conditions.protect, 2);
        assert_eq!(built.state.side_one.substitute_health, 62);
        assert!(built.state.side_one.volatile_statuses.contains(&PokemonVolatileStatus::SUBSTITUTE));
    }

    #[test]
    fn a_pending_wish_carries_over() {
        let mut value = exported();
        value["sides"]["p1"]["wish"] = json!({"turns": 1, "hp": 165});
        let built = built(value, &[]).unwrap();
        assert_eq!(built.state.side_one.wish, (1, 165));
        assert_eq!(built.state.side_two.wish, (0, 0));
    }

    #[test]
    fn with_every_move_kept_from_it_the_opponent_may_switch_to_an_unrevealed_pokemon() {
        let mut value = exported();
        value["sides"]["p2"]["volatiles"] = json!([{"id": "encore", "move": "willowisp", "duration": 2},
                                                   {"id": "taunt", "duration": 2}]);
        assert_eq!(built(value, &[]).unwrap().their_labels, vec!["Unrevealed 1".to_string()]);
    }

    #[test]
    fn slow_start_and_the_paradox_abilities_carry_over() {
        let mut value = exported();
        value["sides"]["p1"]["volatiles"] = json!([{"id": "slowstart", "duration": 3}, {"id": "quarkdrive", "stat": "spe"}]);
        value["sides"]["p2"]["volatiles"] = json!([{"id": "protosynthesis", "stat": "atk"}]);
        let built = built(value, &[]).unwrap();
        let ours = &built.state.side_one;
        assert!(ours.volatile_statuses.contains(&PokemonVolatileStatus::SLOWSTART));
        assert_eq!(ours.volatile_status_durations.slowstart, 3);
        assert!(ours.volatile_statuses.contains(&PokemonVolatileStatus::QUARKDRIVESPE));
        assert!(built.state.side_two.volatile_statuses.contains(&PokemonVolatileStatus::PROTOSYNTHESISATK));
        let mut value = exported();
        value["sides"]["p1"]["volatiles"] = json!([{"id": "quarkdrive"}]);
        assert_eq!(build(&state(value), &[]).err().unwrap(), "quarkdrive without its stat");
    }

    #[test]
    fn an_unknown_volatile_is_reported() {
        let mut value = exported();
        value["sides"]["p1"]["volatiles"] = json!([{"id": "perishsong"}]);
        assert_eq!(built(value, &[]).err().unwrap(), "unknown volatile: perishsong");
    }

    #[test]
    fn weather_without_turns_never_ends_and_terrain_keeps_its_turns() {
        let mut value = exported();
        value["field"] = json!({"weather": "raindance", "weatherTurns": 3, "terrain": "grassyterrain", "terrainTurns": 2,
                                "pseudo": {"trickroom": 4}});
        let built_state = built(value, &[]).unwrap().state;
        assert_eq!((built_state.weather.weather_type, built_state.weather.turns_remaining), (Weather::RAIN, 3));
        assert_eq!((built_state.terrain.terrain_type, built_state.terrain.turns_remaining), (Terrain::GRASSYTERRAIN, 2));
        assert!(built_state.trick_room.active && built_state.trick_room.turns_remaining == 4);
        let mut value = exported();
        value["field"]["weather"] = json!("desolateland");
        assert_eq!(built(value, &[]).unwrap().state.weather.turns_remaining, -1);
    }

    #[test]
    fn the_opponent_never_switches_to_an_unrevealed_pokemon_at_the_root() {
        let built = built(exported(), &[]).unwrap();
        assert!(!built.their_labels.contains(&"Unrevealed 1".to_string()));
        assert!(built.their_labels.contains(&"hydropump+tera".to_string()));
        let mut value = exported();
        value["sides"]["p2"]["pokemon"][1]["revealed"] = json!(true);
        assert!(build(&state(value), &[]).unwrap().their_labels.contains(&"Unrevealed 1".to_string()));
    }

    #[test]
    fn our_candidates_become_root_options_when_the_engine_allows_them() {
        let candidates = vec![
            Action::Move { move_id: "earthquake".to_string(), tera: true },
            Action::Switch { name: "Toxapex".to_string() },
            Action::Move { move_id: "flamethrower".to_string(), tera: false },
        ];
        let built = built(exported(), &candidates).unwrap();
        assert_eq!(built.ours, vec![
            Some(MoveChoice::MoveTera(PokemonMoveIndex::M0)),
            Some(MoveChoice::Switch(PokemonIndex::P1)),
            None,
        ]);
        let mut value = exported();
        value["sides"]["p1"]["pokemon"][1]["terastallized"] = json!(true);   // tera already used
        assert_eq!(build(&state(value), &candidates).unwrap().ours[0], None);
    }

    #[test]
    fn fake_out_only_works_on_the_first_turn() {
        let mut value = exported();
        value["sides"]["p2"]["pokemon"][0]["moves"][3]["id"] = json!("fakeout");
        value["sides"]["p2"]["activeTurns"] = json!(0);
        assert_eq!(built(value.clone(), &[]).unwrap().state.side_two.last_used_move, LastUsedMove::Switch(PokemonIndex::P0));
        value["sides"]["p2"]["activeTurns"] = json!(2);
        let side = built(value, &[]).unwrap().state.side_two;
        assert_eq!(side.last_used_move, LastUsedMove::Move(PokemonMoveIndex::M3));
    }

    #[test]
    fn a_fainted_pokemon_has_no_hp_and_no_status() {
        let mut value = exported();
        value["sides"]["p1"]["pokemon"][1]["hp"] = json!(0);
        value["sides"]["p1"]["pokemon"][1]["fainted"] = json!(true);
        value["sides"]["p1"]["pokemon"][1]["status"] = json!("fnt");
        let toxapex = built(value, &[]).unwrap().state.side_one.pokemon.pkmn[1].clone();
        assert_eq!((toxapex.hp, toxapex.status), (0, PokemonStatus::NONE));
    }
}
