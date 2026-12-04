//! The JSON lines exchanged with deep_search.py (and ElsaMina's engine wrapper).
//!
//! Request: {"id", "states": [ExportedState...], "ours": [Action...], "ms", "iterations", "seed",
//! "threads", "tera_penalty"}. `states` are search_sim.js's exports, one per determinization; `ours` are our root
//! candidates, the same for every state. Each state is searched for `iterations` iterations when
//! that is positive, else for `ms` milliseconds; state i draws from `seed + i`. `threads` states are
//! searched at once (each has its own tree). `tera_penalty` is what a side that terastallized loses
//! in the leaves' evaluation: poke-engine's evaluation charges 75 points (a Pokémon alive at full HP
//! is worth 130) to keep tera for later; 0, the default, leaves when to tera to Gladion's candidates.
//!
//! Reply: {"id", "results": [StateResult per state]} or {"id", "error"} when the request can't be
//! read. A StateResult is {"iterations", "ms", "candidates": [CandidateResult or null per candidate],
//! "opponent": [OptionResult...]} or {"error"} when that state couldn't be built (an id the engine
//! doesn't know, a candidate it can't play...). Scores are poke-engine's mean scores, in [0, 1]
//! from our side's view and relative to the root's evaluation (0.5: as good as the root).
//!
//! With "turn": {"theirs": label}, each state plays one turn instead (turn.rs): our first candidate
//! against that opponent action, and its result is {"outcomes": [Outcome...]}.

use serde::{Deserialize, Serialize};
use std::collections::BTreeMap;

#[derive(Debug, Deserialize)]
pub struct Request {
    pub id: serde_json::Value,
    pub states: Vec<ExportedState>,
    pub ours: Vec<Action>,
    #[serde(default)]
    pub ms: u64,
    #[serde(default)]
    pub iterations: u32,
    #[serde(default)]
    pub seed: u64,
    #[serde(default = "one")]
    pub threads: usize,
    /// The evaluation points a side loses once it has terastallized (poke-engine's evaluation: 75)
    #[serde(default)]
    pub tera_penalty: f32,
    /// Plays one turn instead of searching (turn.rs)
    #[serde(default)]
    pub turn: Option<TurnRequest>,
}

/// The opponent's action of a played turn, labeled as in the search's replies.
#[derive(Debug, Deserialize)]
pub struct TurnRequest {
    pub theirs: String,
}

fn one() -> usize {
    1
}

/// One of our candidates, as search.py's sim_action writes it.
#[derive(Debug, Clone, Deserialize)]
#[serde(tag = "kind", rename_all = "lowercase")]
pub enum Action {
    Move {
        #[serde(rename = "move")]
        move_id: String,
        #[serde(default)]
        tera: bool,
    },
    Switch {
        name: String,
    },
}

/// A determinization as search_sim.js's exportState writes it (fields the engine doesn't use, such
/// as the turn or a move's max PP, are left out).
#[derive(Debug, Clone, Deserialize)]
pub struct ExportedState {
    pub us: String,
    pub sides: BTreeMap<String, ExportedSide>,
    #[serde(default)]
    pub field: ExportedField,
}

#[derive(Debug, Clone, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct ExportedSide {
    pub active: i32,
    pub pokemon: Vec<ExportedPokemon>,
    #[serde(default)]
    pub boosts: BTreeMap<String, i8>,
    #[serde(default)]
    pub volatiles: Vec<ExportedVolatile>,
    #[serde(default)]
    pub active_turns: i32,
    #[serde(default)]
    pub toxic_stage: i8,
    #[serde(default)]
    pub conditions: BTreeMap<String, i32>,
    /// The Wish pending in its active's slot
    #[serde(default)]
    pub wish: Option<ExportedWish>,
}

/// A pending Wish: the ends of turn before it heals (1: this one) and how much it heals
#[derive(Debug, Clone, Deserialize)]
pub struct ExportedWish {
    pub turns: i8,
    pub hp: i16,
}

#[derive(Debug, Clone, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct ExportedPokemon {
    pub name: String,
    pub species: String,
    pub level: i8,
    pub types: Vec<String>,
    #[serde(default)]
    pub base_types: Vec<String>,
    pub hp: i16,
    pub maxhp: i16,
    pub stats: BTreeMap<String, i16>,
    pub moves: Vec<ExportedMove>,
    #[serde(default)]
    pub item: String,
    #[serde(default)]
    pub ability: String,
    #[serde(default)]
    pub base_ability: String,
    #[serde(default)]
    pub tera_type: String,
    #[serde(default)]
    pub terastallized: bool,
    #[serde(default)]
    pub status: String,
    #[serde(default)]
    pub sleep_turns: i8,
    #[serde(default)]
    pub weightkg: f32,
    #[serde(default)]
    pub revealed: bool,
    #[serde(default)]
    pub fainted: bool,
}

#[derive(Debug, Clone, Deserialize)]
pub struct ExportedMove {
    pub id: String,
    pub pp: i32,
}

#[derive(Debug, Clone, Deserialize)]
pub struct ExportedVolatile {
    pub id: String,
    #[serde(default)]
    pub duration: Option<i32>,
    #[serde(default, rename = "move")]
    pub move_id: Option<String>,
    #[serde(default)]
    pub hp: Option<i16>,
    #[serde(default)]
    pub count: Option<i32>,
    /// Protosynthesis and Quark Drive: the stat they raise
    #[serde(default)]
    pub stat: Option<String>,
}

#[derive(Debug, Clone, Default, Deserialize)]
#[serde(rename_all = "camelCase")]
pub struct ExportedField {
    #[serde(default)]
    pub weather: String,
    #[serde(default)]
    pub weather_turns: i32,
    #[serde(default)]
    pub terrain: String,
    #[serde(default)]
    pub terrain_turns: i32,
    #[serde(default)]
    pub pseudo: BTreeMap<String, i32>,
}

#[derive(Debug, Serialize)]
pub struct Reply {
    pub id: serde_json::Value,
    #[serde(skip_serializing_if = "Option::is_none")]
    pub results: Option<Vec<StateResult>>,
    #[serde(skip_serializing_if = "Option::is_none")]
    pub error: Option<String>,
}

#[derive(Debug, Serialize, PartialEq)]
#[serde(untagged)]
pub enum StateResult {
    Searched {
        iterations: u32,
        /// how long its search took (one core's time: a state is searched on one thread)
        ms: f64,
        candidates: Vec<Option<OptionResult>>,
        opponent: Vec<OptionResult>,
    },
    Played {
        outcomes: Vec<Outcome>,
    },
    Failed {
        error: String,
    },
}

/// An outcome of a played turn: its probability (0-100) and every Pokémon's HP after it, in the
/// exported order.
#[derive(Debug, Serialize, PartialEq)]
pub struct Outcome {
    pub percentage: f32,
    pub ours: Vec<i16>,
    pub theirs: Vec<i16>,
}

/// A root option's statistics: how many iterations chose it and its mean score.
#[derive(Debug, Clone, Serialize, PartialEq)]
pub struct OptionResult {
    #[serde(skip_serializing_if = "Option::is_none")]
    pub label: Option<String>,
    pub visits: u32,
    pub score: f32,
}
