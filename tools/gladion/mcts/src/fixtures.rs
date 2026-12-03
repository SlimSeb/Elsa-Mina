//! A small exported determinization for the unit tests: we are p1, Garchomp against Rotom-Wash,
//! each with one Pokémon on the bench (the opponent's one unrevealed).

use crate::protocol::{Action, ExportedState};
use serde_json::{json, Value};

fn mon(name: &str, species: &str, types: &[&str], moves: &[&str], item: &str, ability: &str, revealed: bool) -> Value {
    json!({
        "name": name, "species": species, "level": 80, "types": types, "baseTypes": types,
        "hp": 250, "maxhp": 250, "stats": {"atk": 200, "def": 180, "spa": 150, "spd": 170, "spe": 190},
        "moves": moves.iter().map(|id| json!({"id": id, "pp": 16, "maxpp": 16})).collect::<Vec<_>>(),
        "item": item, "ability": ability, "baseAbility": ability, "teraType": "steel", "terastallized": false,
        "status": "", "sleepTurns": 0, "weightkg": 95.0, "revealed": revealed, "fainted": false,
    })
}

pub fn exported() -> Value {
    json!({
        "us": "p1", "turn": 3,
        "sides": {
            "p1": {
                "active": 0, "activeTurns": 2, "toxicStage": 0, "volatiles": [], "conditions": {},
                "boosts": {"atk": 0, "def": 0, "spa": 0, "spd": 0, "spe": 0, "accuracy": 0, "evasion": 0},
                "pokemon": [
                    mon("Garchomp", "garchomp", &["Dragon", "Ground"], &["earthquake", "outrage", "stealthrock", "swordsdance"],
                        "lifeorb", "roughskin", true),
                    mon("Toxapex", "toxapex", &["Poison", "Water"], &["protect", "surf", "toxic", "recover"],
                        "blacksludge", "regenerator", true),
                ],
            },
            "p2": {
                "active": 0, "activeTurns": 1, "toxicStage": 0, "volatiles": [], "conditions": {"stealthrock": 1},
                "boosts": {},
                "pokemon": [
                    mon("Rotom-Wash", "rotomwash", &["Electric", "Water"], &["hydropump", "willowisp", "voltswitch", "painsplit"],
                        "leftovers", "levitate", true),
                    mon("Unrevealed 1", "corviknight", &["Flying", "Steel"], &["bravebird", "roost", "uturn", "bodypress"],
                        "leftovers", "pressure", false),
                ],
            },
        },
        "field": {"weather": "", "weatherTurns": 0, "terrain": "", "terrainTurns": 0, "pseudo": {}},
    })
}

pub fn state(value: Value) -> ExportedState {
    serde_json::from_value(value).expect("a valid export")
}

pub fn moves(ids: &[&str]) -> Vec<Action> {
    ids.iter().map(|id| Action::Move { move_id: id.to_string(), tera: false }).collect()
}
