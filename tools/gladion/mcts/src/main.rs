//! gladion-mcts: poke-engine's MCTS for Gladion's deep search (deep_search.py, ElsaMina's
//! deep strategies), one JSON request per line on stdin, one reply per line on stdout. See
//! protocol.rs for the messages, convert.rs for the states, search.rs for the search.

mod convert;
#[cfg(test)]
mod fixtures;
mod light_clay;
mod protocol;
mod search;
mod turn;

use protocol::{Action, ExportedState, OptionResult, Reply, Request, StateResult};
use search::Budget;
use std::io::{BufRead, Write};
use std::panic::{catch_unwind, AssertUnwindSafe};
use std::time::Duration;

/// Searches one determinization (see protocol.rs's StateResult).
fn search_state(exported: &ExportedState, ours: &[Action], budget: Budget, seed: u64, tera_penalty: f32) -> StateResult {
    let built = match convert::build(exported, ours) {
        Ok(built) => built,
        Err(error) => return StateResult::Failed { error },
    };
    let roots: Vec<_> = built.ours.iter().flatten().copied().collect();
    if roots.is_empty() {
        return StateResult::Failed { error: "none of our candidates can be played".to_string() };
    }
    let mut state = built.state;
    let start = std::time::Instant::now();
    let result = search::search(&mut state, &roots, &built.theirs, budget, seed, tera_penalty);
    let ms = start.elapsed().as_secs_f64() * 1000.0;
    let mut stats = result.ours.iter();
    let candidates = built
        .ours
        .iter()
        .map(|option| {
            option.and_then(|_| stats.next()).map(|stat| OptionResult { label: None, visits: stat.visits, score: stat.mean() })
        })
        .collect();
    let opponent = result
        .theirs
        .iter()
        .zip(built.their_labels)
        .map(|(stat, label)| OptionResult { label: Some(label), visits: stat.visits, score: stat.mean() })
        .collect();
    StateResult::Searched { iterations: result.iterations, ms, candidates, opponent }
}

/// Plays the request's turn from one determinization (turn.rs).
fn play_turn(exported: &ExportedState, ours: &[Action], theirs: &str) -> StateResult {
    let them = if exported.us == "p1" { "p2" } else { "p1" };
    let counts = (
        exported.sides.get(&exported.us).map_or(0, |side| side.pokemon.len()),
        exported.sides.get(them).map_or(0, |side| side.pokemon.len()),
    );
    match convert::build(exported, ours).and_then(|mut built| turn::play(&mut built, theirs, counts)) {
        Ok(outcomes) => StateResult::Played { outcomes },
        Err(error) => StateResult::Failed { error },
    }
}

/// search_state, an engine panic turned into a failed state.
fn guarded(request: &Request, exported: &ExportedState, budget: Budget, seed: u64) -> StateResult {
    let run = || match &request.turn {
        Some(turn) => play_turn(exported, &request.ours, &turn.theirs),
        None => search_state(exported, &request.ours, budget, seed, request.tera_penalty),
    };
    catch_unwind(AssertUnwindSafe(run)).unwrap_or_else(|payload| {
        let message = payload
            .downcast_ref::<String>()
            .cloned()
            .or_else(|| payload.downcast_ref::<&str>().map(|text| text.to_string()))
            .unwrap_or_else(|| "unknown".to_string());
        StateResult::Failed { error: format!("engine panic: {}", message) }
    })
}

/// Every state of the request, `threads` at once; state i draws from seed + i.
fn handle(request: &Request) -> Vec<StateResult> {
    let budget = Budget { iterations: request.iterations, time: Duration::from_millis(request.ms) };
    let threads = request.threads.clamp(1, request.states.len().max(1));
    let indexed: Vec<(usize, &ExportedState)> = request.states.iter().enumerate().collect();
    let mut results: Vec<Option<StateResult>> = (0..request.states.len()).map(|_| None).collect();
    for chunk in indexed.chunks(threads) {
        let searched: Vec<(usize, StateResult)> = std::thread::scope(|scope| {
            let handles: Vec<_> = chunk
                .iter()
                .map(|&(index, exported)| {
                    let seed = request.seed.wrapping_add(index as u64);
                    scope.spawn(move || (index, guarded(request, exported, budget, seed)))
                })
                .collect();
            handles.into_iter().map(|handle| handle.join().expect("guarded never panics")).collect()
        });
        for (index, result) in searched {
            results[index] = Some(result);
        }
    }
    results.into_iter().map(|result| result.expect("every state searched")).collect()
}

fn reply_to(line: &str) -> Reply {
    match serde_json::from_str::<Request>(line) {
        Ok(request) => Reply { results: Some(handle(&request)), error: None, id: request.id },
        Err(error) => {
            let id = serde_json::from_str::<serde_json::Value>(line)
                .ok()
                .and_then(|value| value.get("id").cloned())
                .unwrap_or(serde_json::Value::Null);
            Reply { id, results: None, error: Some(format!("bad request: {}", error)) }
        }
    }
}

fn main() {
    // Panics are reported in the replies (guarded); keep stderr quiet
    std::panic::set_hook(Box::new(|_| {}));
    let stdin = std::io::stdin();
    let mut stdout = std::io::stdout().lock();
    for line in stdin.lock().lines() {
        let Ok(line) = line else { break };
        if line.trim().is_empty() {
            continue;
        }
        let reply = reply_to(&line);
        let text = serde_json::to_string(&reply).unwrap_or_else(|error| format!("{{\"id\":null,\"error\":\"{}\"}}", error));
        if writeln!(stdout, "{}", text).and_then(|_| stdout.flush()).is_err() {
            break;
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;
    use crate::fixtures::exported;
    use serde_json::{json, Value};

    fn reply(request: Value) -> Value {
        serde_json::to_value(reply_to(&request.to_string())).unwrap()
    }

    fn request(states: Vec<Value>, threads: usize) -> Value {
        json!({"id": 4, "states": states, "iterations": 1500, "seed": 9, "threads": threads,
               "ours": [{"kind": "move", "move": "earthquake", "tera": false},
                        {"kind": "move", "move": "flamethrower", "tera": false},
                        {"kind": "switch", "name": "Toxapex"}]})
    }

    #[test]
    fn each_state_gets_its_candidates_and_the_opponent_options() {
        let out = reply(request(vec![exported()], 1));
        assert_eq!(out["id"], 4);
        let result = &out["results"][0];
        assert_eq!(result["iterations"], 1500);
        assert!(result["candidates"][0]["visits"].as_u64().unwrap() > 0);
        assert!(result["candidates"][1].is_null());   // no Flamethrower: not a root option
        assert!(result["candidates"][2]["score"].as_f64().is_some());
        assert!(result["opponent"].as_array().unwrap().iter().any(|option| option["label"] == "willowisp"));
    }

    #[test]
    fn a_state_that_cannot_be_built_fails_alone() {
        let mut broken = exported();
        broken["sides"]["p2"]["pokemon"][0]["item"] = json!("scopelens");
        let out = reply(request(vec![exported(), broken], 1));
        assert!(out["results"][0]["candidates"].is_array());
        assert_eq!(out["results"][1]["error"], "unknown item: scopelens");
    }

    #[test]
    fn threads_change_nothing_but_the_time() {
        let states = vec![exported(), exported(), exported()];
        let without_time = |mut out: Value| {
            for result in out["results"].as_array_mut().unwrap() {
                assert!(result["ms"].as_f64().unwrap() >= 0.0);
                result.as_object_mut().unwrap().remove("ms");
            }
            out["results"].clone()
        };
        assert_eq!(without_time(reply(request(states.clone(), 1))), without_time(reply(request(states, 3))));
    }

    #[test]
    fn a_turn_request_plays_one_turn_and_reports_every_outcome() {
        let out = reply(json!({"id": 2, "states": [exported()], "turn": {"theirs": "hydropump"},
                               "ours": [{"kind": "move", "move": "outrage", "tera": false}]}));
        let outcomes = out["results"][0]["outcomes"].as_array().unwrap().clone();
        let total: f64 = outcomes.iter().map(|outcome| outcome["percentage"].as_f64().unwrap()).sum();
        assert!((total - 100.0).abs() < 0.01, "{}", total);
        // Outrage hits Rotom-Wash (Hydro Pump misses 20% of the time): its HP drops in every outcome
        assert!(outcomes.iter().all(|outcome| outcome["theirs"][0].as_i64().unwrap() < 250));
        assert_eq!(outcomes[0]["ours"].as_array().unwrap().len(), 2);
        let missing = reply(json!({"id": 3, "states": [exported()], "turn": {"theirs": "surf"},
                                   "ours": [{"kind": "move", "move": "outrage", "tera": false}]}));
        assert_eq!(missing["results"][0]["error"], "the opponent can't play surf");
    }

    #[test]
    fn a_request_that_cannot_be_read_gets_an_error() {
        let out = serde_json::to_value(reply_to("{\"id\": 5, \"states\": 3}")).unwrap();
        assert_eq!(out["id"], 5);
        assert!(out["error"].as_str().unwrap().starts_with("bad request"));
    }
}
