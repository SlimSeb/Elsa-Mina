//! Light Clay, which poke-engine doesn't have: Reflect, Light Screen and Aurora Veil set by its
//! holder last 8 turns instead of 5. The converter gives the holder `LIGHT_CLAY`, poke-engine's
//! UNKNOWNITEM: an item with no effect of its own, but an item (Knock Off's boost, Acrobatics,
//! Trick, the evaluation's bonus for holding one). The search then lengthens, in the instructions
//! of each turn it expands, the screen such a holder sets (`lengthen_screens`).
//!
//! UNKNOWNITEM stands for nothing else: the converter turns every other unknown item into an error.

use poke_engine::choices::Choices;
use poke_engine::engine::items::Items;
use poke_engine::engine::state::MoveChoice;
use poke_engine::instruction::{Instruction, StateInstructions};
use poke_engine::state::{PokemonSideCondition, SideReference, State};

/// The item the converter gives a Light Clay holder.
pub const LIGHT_CLAY: Items = Items::UNKNOWNITEM;

/// Light Clay's 8 turns minus poke-engine's 5 (genx SIDE_CONDITION_DURATION).
const EXTRA_TURNS: i8 = 3;

fn screen(id: Choices) -> Option<PokemonSideCondition> {
    match id {
        Choices::REFLECT => Some(PokemonSideCondition::Reflect),
        Choices::LIGHTSCREEN => Some(PokemonSideCondition::LightScreen),
        Choices::AURORAVEIL => Some(PokemonSideCondition::AuroraVeil),
        _ => None,
    }
}

/// The screen `choice` sets for 8 turns: a screen move used by a Light Clay holder.
fn lengthened(state: &State, side_ref: SideReference, choice: &MoveChoice) -> Option<PokemonSideCondition> {
    let index = match choice {
        MoveChoice::Move(index) | MoveChoice::MoveTera(index) | MoveChoice::MoveMega(index) => index,
        _ => return None,
    };
    let active = state.get_side_immutable(&side_ref).get_active_immutable();
    if active.item != LIGHT_CLAY {
        return None;
    }
    screen(active.moves[index].id)
}

/// One outcome's instructions with the screen set for 8 turns: poke-engine sets it from 0 to 5, and
/// a move that breaks it the same turn (Raging Bull: poke-engine's Brick Break and Psychic Fangs
/// don't) takes away what was there, now 8. The end of turn's -1 stays. A Court Change the same turn
/// would hand the opponent 5 turns, not 8.
fn lengthen(outcome: &mut StateInstructions, side_ref: SideReference, condition: PokemonSideCondition, start: i8) {
    let mut engine_turns = start;
    let mut turns = start;
    for instruction in outcome.instruction_list.iter_mut() {
        let Instruction::ChangeSideCondition(change) = instruction else { continue };
        if change.side_ref != side_ref || change.side_condition != condition {
            continue;
        }
        let engine_after = engine_turns + change.amount;
        if engine_turns == 0 && change.amount > 0 {
            change.amount += EXTRA_TURNS;
        } else if engine_after == 0 {
            change.amount = -turns;
        }
        engine_turns = engine_after;
        turns += change.amount;
    }
}

/// The turn's outcomes (from `state`, side one playing `s1_move` and side two `s2_move`) with each
/// screen a Light Clay holder sets lasting 8 turns.
pub fn lengthen_screens(state: &State, s1_move: &MoveChoice, s2_move: &MoveChoice, outcomes: &mut [StateInstructions]) {
    for (side_ref, choice) in [(SideReference::SideOne, s1_move), (SideReference::SideTwo, s2_move)] {
        let Some(condition) = lengthened(state, side_ref, choice) else { continue };
        let start = state.get_side_immutable(&side_ref).get_side_condition(condition);
        for outcome in outcomes.iter_mut() {
            lengthen(outcome, side_ref, condition, start);
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::convert::build;
    use crate::fixtures::{exported, moves, state};
    use poke_engine::engine::generate_instructions::generate_instructions_from_move_pair;
    use serde_json::{json, Value};

    /// Garchomp (ours, holding `item`) uses `screen_move` against a slower Rotom-Wash's `their_move`,
    /// under `weather`.
    fn turn(item: &str, screen_move: &str, their_move: &str, weather: &str) -> (State, MoveChoice, MoveChoice) {
        let mut value: Value = exported();
        value["field"]["weather"] = json!(weather);
        value["field"]["weatherTurns"] = json!(if weather.is_empty() { 0 } else { 5 });
        let garchomp = &mut value["sides"]["p1"]["pokemon"][0];
        garchomp["item"] = json!(item);
        garchomp["moves"][3]["id"] = json!(screen_move);
        let rotom = &mut value["sides"]["p2"]["pokemon"][0];
        rotom["moves"][0]["id"] = json!(their_move);
        rotom["stats"]["spe"] = json!(100);
        let built = build(&state(value), &moves(&[screen_move])).unwrap();
        let theirs = built.theirs[built.their_labels.iter().position(|label| label == their_move).unwrap()];
        (built.state, built.ours[0].unwrap(), theirs)
    }

    /// The screen's turns left after each outcome of the turn, lengthened.
    fn turns_left(item: &str, screen_move: &str, their_move: &str, weather: &str, condition: PokemonSideCondition)
                  -> Vec<i8> {
        let (mut state, ours, theirs) = turn(item, screen_move, their_move, weather);
        let before = state.serialize();
        let mut outcomes = generate_instructions_from_move_pair(&mut state, &ours, &theirs, false);
        lengthen_screens(&state, &ours, &theirs, &mut outcomes);
        let left = outcomes
            .iter()
            .map(|outcome| {
                state.apply_instructions(&outcome.instruction_list);
                let left = state.side_one.get_side_condition(condition);
                state.reverse_instructions(&outcome.instruction_list);
                left
            })
            .collect();
        assert_eq!(state.serialize(), before);
        left
    }

    #[test]
    fn the_holders_screen_lasts_eight_turns() {
        // 8 set, 7 left after the end of turn's -1
        let reflect = turns_left("lightclay", "reflect", "painsplit", "", PokemonSideCondition::Reflect);
        assert!(!reflect.is_empty() && reflect.iter().all(|left| *left == 7), "{:?}", reflect);
        let light_screen = turns_left("lightclay", "lightscreen", "painsplit", "", PokemonSideCondition::LightScreen);
        assert!(light_screen.iter().all(|left| *left == 7), "{:?}", light_screen);
    }

    #[test]
    fn without_light_clay_a_screen_lasts_five_turns() {
        let reflect = turns_left("leftovers", "reflect", "painsplit", "", PokemonSideCondition::Reflect);
        assert!(!reflect.is_empty() && reflect.iter().all(|left| *left == 4), "{:?}", reflect);
    }

    #[test]
    fn a_screen_broken_the_same_turn_is_gone_whole() {
        let reflect = turns_left("lightclay", "reflect", "ragingbull", "", PokemonSideCondition::Reflect);
        assert!(!reflect.is_empty() && reflect.iter().all(|left| *left == 0), "{:?}", reflect);
    }

    #[test]
    fn aurora_veil_lasts_eight_turns_in_snow_and_still_fails_without() {
        let veil = turns_left("lightclay", "auroraveil", "painsplit", "snowscape", PokemonSideCondition::AuroraVeil);
        assert!(!veil.is_empty() && veil.iter().all(|left| *left == 7), "{:?}", veil);
        let veil = turns_left("lightclay", "auroraveil", "painsplit", "", PokemonSideCondition::AuroraVeil);
        assert!(veil.iter().all(|left| *left == 0), "{:?}", veil);
    }
}
