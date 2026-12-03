//! poke-engine's MCTS (`mcts::perform_mcts`), run here with a seeded generator and an exact
//! iteration count, so that a search can be replayed. `perform_mcts` draws from an unseeded
//! generator and checks its limit every 1,000 iterations; its `Node` is public, so the loop is
//! the same four steps on it: selection, expansion, the leaf's evaluation, backpropagation. The
//! expansion is poke-engine's with Light Clay's screens lengthened (light_clay.rs), the leaf's
//! evaluation poke-engine's except for what it charges for a used tera (`tera_penalty`).

use crate::light_clay::lengthen_screens;
use poke_engine::engine::evaluate::evaluate;
use poke_engine::engine::generate_instructions::generate_instructions_from_move_pair;
use poke_engine::engine::state::MoveChoice;
use poke_engine::instruction::StateInstructions;
use poke_engine::mcts::{MoveNode, Node};
use poke_engine::state::{Side, State};
use rand::rngs::StdRng;
use rand::{Rng, SeedableRng};
use std::collections::HashMap;
use std::time::{Duration, Instant};

/// How long a search runs: `iterations` when positive, else `time`.
#[derive(Debug, Clone, Copy)]
pub struct Budget {
    pub iterations: u32,
    pub time: Duration,
}

/// What poke-engine's evaluation charges a side that terastallized (genx/evaluate.rs USED_TERA).
const ENGINE_TERA_PENALTY: f32 = 75.0;

/// Whether a Pokémon of the side has terastallized (as poke-engine's evaluation checks it).
fn used_tera(side: &Side) -> bool {
    side.pokemon.into_iter().any(|pokemon| pokemon.terastallized)
}

/// poke-engine's evaluation with `tera_penalty` points charged for a used tera instead of its own 75.
pub fn evaluation(state: &State, tera_penalty: f32) -> f32 {
    let refund = ENGINE_TERA_PENALTY - tera_penalty;
    evaluate(state) + refund * (used_tera(&state.side_one) as i32 - used_tera(&state.side_two) as i32) as f32
}

/// poke-engine's leaf score (mcts.rs's `Node::rollout`, which doesn't roll out): 1 or 0 when the battle
/// ended, else the evaluation relative to the root's through its sigmoid (200 points: about 0.92).
fn leaf_score(state: &State, root_evaluation: f32, tera_penalty: f32) -> f32 {
    let over = state.battle_is_over();
    if over != 0.0 {
        return if over > 0.0 { 1.0 } else { 0.0 };
    }
    1.0 / (1.0 + (-0.0125 * (evaluation(state, tera_penalty) - root_evaluation)).exp())
}

/// Iterations between two looks at the clock.
const CLOCK_EVERY: u32 = 64;
/// poke-engine's own cap on a tree.
const MAX_ITERATIONS: u32 = 10_000_000;

/// One root option's statistics: its visits and its total score from side one's view.
#[derive(Debug, Clone, Copy, PartialEq)]
pub struct RootStats {
    pub visits: u32,
    pub total: f32,
}

impl RootStats {
    pub fn mean(&self) -> f32 {
        if self.visits == 0 {
            0.5
        } else {
            self.total / self.visits as f32
        }
    }
}

/// The root's statistics after a search: side one's options, side two's (side two's totals are
/// from side one's view too), and the iterations run.
#[derive(Debug, Clone, PartialEq)]
pub struct SearchResult {
    pub ours: Vec<RootStats>,
    pub theirs: Vec<RootStats>,
    pub iterations: u32,
}

type Children = HashMap<(usize, usize, usize), Box<[Node]>>;

/// One of `nodes` drawn by its outcome's probability (poke-engine's `Node::sample_node`).
fn sample(nodes: &mut [Node], rng: &mut StdRng) -> *mut Node {
    let total: f32 = nodes.iter().map(|node| node.instructions.percentage.max(0.0)).sum();
    let mut threshold = rng.random_range(0.0..total);
    for node in nodes.iter_mut() {
        threshold -= node.instructions.percentage.max(0.0);
        if threshold <= 0.0 {
            return node as *mut Node;
        }
    }
    // rounding left some threshold: the last one
    let last = nodes.len() - 1;
    &mut nodes[last] as *mut Node
}

/// poke-engine's `Node::expand`, the turn's outcomes with Light Clay's screens lengthened before they
/// become `node`'s children: the pair of options' outcomes are generated, one drawn and applied to
/// `state`, the leaf returned.
///
/// # Safety
/// As poke-engine's: `node` is alive and in the tree, its options populated (by `selection`).
unsafe fn expand(node: *mut Node, state: &mut State, our_index: usize, their_index: usize, children: &mut Children,
                 rng: &mut StdRng) -> *mut Node {
    let parent = &*node;
    let s1_move = parent.s1_options.as_ref().unwrap()[our_index].move_choice;
    let s2_move = parent.s2_options.as_ref().unwrap()[their_index].move_choice;
    // a finished battle, or nothing for either side to do: nothing to expand
    if (state.battle_is_over() != 0.0 && !parent.root) || (s1_move == MoveChoice::None && s2_move == MoveChoice::None) {
        return node;
    }
    let branch_on_damage = parent.root || (*parent.parent).root;
    let mut outcomes = generate_instructions_from_move_pair(state, &s1_move, &s2_move, branch_on_damage);
    lengthen_screens(state, &s1_move, &s2_move, &mut outcomes);
    let mut nodes: Box<[Node]> = outcomes
        .into_iter()
        .map(|instructions| Node {
            root: false,
            parent: node,
            times_visited: 0,
            instructions,
            s1_choice: our_index as u8,
            s2_choice: their_index as u8,
            s1_options: None,
            s2_options: None,
        })
        .collect();
    let leaf = sample(&mut nodes, rng);
    state.apply_instructions(&(*leaf).instructions.instruction_list);
    // the boxed slice never moves: the children map's keys and the nodes' parent pointers stay valid
    children.insert((node as usize, our_index, their_index), nodes);
    leaf
}

fn options(choices: &[MoveChoice]) -> Option<Vec<MoveNode>> {
    Some(choices.iter().map(|choice| MoveNode { move_choice: *choice, total_score: 0.0, visits: 0 }).collect())
}

/// MCTS from `state` with these root options, the generator seeded with `seed`, leaves scored with
/// `tera_penalty` (see evaluation). `state` is the same afterwards (each iteration undoes its
/// instructions).
pub fn search(state: &mut State, ours: &[MoveChoice], theirs: &[MoveChoice], budget: Budget, seed: u64,
              tera_penalty: f32) -> SearchResult {
    let mut rng = StdRng::seed_from_u64(seed);
    let mut root = Node {
        root: true,
        parent: std::ptr::null_mut(),
        times_visited: 0,
        instructions: StateInstructions::default(),
        s1_choice: 0,
        s2_choice: 0,
        s1_options: options(ours),
        s2_options: options(theirs),
    };
    let mut children: Children = HashMap::new();
    let root_evaluation = evaluation(state, tera_penalty);
    let limit = if budget.iterations > 0 { budget.iterations.min(MAX_ITERATIONS) } else { MAX_ITERATIONS };
    let start = Instant::now();
    let mut iterations = 0;
    while iterations < limit {
        // SAFETY: as in poke-engine's mcts_iteration. The tree's nodes live in `children` (boxed
        // slices that never move) or are `root`, both alive for the whole loop.
        unsafe {
            let (node, our_index, their_index) = root.selection(state, &mut children, &mut rng);
            let leaf = expand(node, state, our_index, their_index, &mut children, &mut rng);
            let score = leaf_score(state, root_evaluation, tera_penalty);
            (*leaf).backpropagate(score, state);
        }
        iterations += 1;
        if budget.iterations == 0 && iterations % CLOCK_EVERY == 0 && start.elapsed() >= budget.time {
            break;
        }
    }
    let stats = |nodes: &Option<Vec<MoveNode>>| -> Vec<RootStats> {
        nodes
            .iter()
            .flatten()
            .map(|node| RootStats { visits: node.visits, total: node.total_score })
            .collect()
    };
    // side two's nodes total 1 - score per visit: turn them back to side one's view
    let theirs = stats(&root.s2_options)
        .into_iter()
        .map(|own: RootStats| RootStats { visits: own.visits, total: own.visits as f32 - own.total })
        .collect();
    SearchResult { ours: stats(&root.s1_options), theirs, iterations }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::convert::build;
    use crate::fixtures::{exported, moves, state};

    fn root() -> (State, Vec<MoveChoice>, Vec<MoveChoice>) {
        let built = build(&state(exported()), &moves(&["earthquake", "outrage", "swordsdance"])).unwrap();
        (built.state, built.ours.into_iter().flatten().collect(), built.theirs)
    }

    fn iterations(count: u32) -> Budget {
        Budget { iterations: count, time: Duration::ZERO }
    }

    #[test]
    fn a_seeded_search_replays_exactly_and_leaves_the_state_as_it_was() {
        let (mut state, ours, theirs) = root();
        let before = state.serialize();
        let first = search(&mut state, &ours, &theirs, iterations(3000), 11, 0.0);
        let again = search(&mut state, &ours, &theirs, iterations(3000), 11, 0.0);
        assert_eq!(first, again);
        assert_eq!(state.serialize(), before);
        assert_eq!(first.iterations, 3000);
        assert_eq!(first.ours.iter().map(|stats| stats.visits).sum::<u32>(), 3000);
        assert_eq!(first.theirs.iter().map(|stats| stats.visits).sum::<u32>(), 3000);
        assert_ne!(first, search(&mut state, &ours, &theirs, iterations(3000), 12, 0.0));
    }

    #[test]
    fn scores_are_from_our_side_and_between_zero_and_one() {
        let (mut state, ours, theirs) = root();
        let result = search(&mut state, &ours, &theirs, iterations(2000), 3, 0.0);
        for stats in result.ours.iter().chain(&result.theirs) {
            assert!((0.0..=1.0).contains(&stats.mean()), "{:?}", stats);
        }
    }

    #[test]
    fn a_time_budget_stops_the_search() {
        let (mut state, ours, theirs) = root();
        let start = Instant::now();
        let result = search(&mut state, &ours, &theirs, Budget { iterations: 0, time: Duration::from_millis(30) }, 1, 0.0);
        assert!(start.elapsed() < Duration::from_millis(500));
        assert!(result.iterations > 0);
    }

    #[test]
    fn the_tera_penalty_is_what_a_side_that_terastallized_loses() {
        let (mut state, _, _) = root();
        let plain = evaluation(&state, 0.0);
        assert_eq!(evaluation(&state, ENGINE_TERA_PENALTY), evaluate(&state));
        state.side_one.get_active().terastallized = true;
        assert_eq!(evaluation(&state, 0.0), plain);
        assert_eq!(evaluation(&state, 30.0), plain - 30.0);
        state.side_two.get_active().terastallized = true;
        assert_eq!(evaluation(&state, 30.0), plain);
    }
}
