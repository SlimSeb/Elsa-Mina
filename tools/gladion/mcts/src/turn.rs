//! One turn played from a determinization (the request's "turn"): our first candidate against the
//! opponent's action labeled `theirs`, every outcome poke-engine generates (damage at the average
//! roll, no damage branches), each with its probability and every Pokémon's HP after it. Used to
//! check the engine against Showdown (deep_fidelity.py), not by the search.

use crate::convert::Built;
use crate::light_clay::lengthen_screens;
use crate::protocol::Outcome;
use poke_engine::engine::generate_instructions::generate_instructions_from_move_pair;
use poke_engine::state::Side;

fn hp(side: &Side, count: usize) -> Vec<i16> {
    side.pokemon.pkmn.iter().take(count).map(|pokemon| pokemon.hp).collect()
}

/// The outcomes of the turn (see the module docstring); `counts` are each side's Pokémon (ours,
/// theirs) as exported.
pub fn play(built: &mut Built, theirs: &str, counts: (usize, usize)) -> Result<Vec<Outcome>, String> {
    let ours = built.ours.first().copied().flatten().ok_or("our action can't be played")?;
    let index = built
        .their_labels
        .iter()
        .position(|label| label == theirs)
        .ok_or_else(|| format!("the opponent can't play {}", theirs))?;
    let their_choice = built.theirs[index];
    let state = &mut built.state;
    let mut outcomes = generate_instructions_from_move_pair(state, &ours, &their_choice, false);
    lengthen_screens(state, &ours, &their_choice, &mut outcomes);
    Ok(outcomes
        .iter()
        .map(|outcome| {
            state.apply_instructions(&outcome.instruction_list);
            let played = Outcome {
                percentage: outcome.percentage,
                ours: hp(&state.side_one, counts.0),
                theirs: hp(&state.side_two, counts.1),
            };
            state.reverse_instructions(&outcome.instruction_list);
            played
        })
        .collect())
}
