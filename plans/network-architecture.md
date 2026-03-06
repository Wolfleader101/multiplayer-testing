# Godot Multiplayer FPS — Networking Architecture Plan

> Server-Authoritative | ENet (dev) + GodotSteam (production) | Tick-Based Simulation

---

## Core Philosophy

In server-authoritative architecture, **the server owns all game state**. Clients are essentially "dumb renderers" that send inputs and receive state updates. The server validates everything — position, hits, health, ammo. Clients never trust themselves.

The three pillars:

- **Authority** — server is always right, clients never self-validate
- **Prediction** — local player acts immediately, reconciles with server
- **Interpolation** — all remote entities rendered slightly in the past for smoothness

---

## Layer 1: Transport Abstraction

Wrap `MultiplayerPeer` behind a `NetworkManager` singleton so ENet and GodotSteam are fully interchangeable. All game systems talk to the Multiplayer API — never directly to the peer backend.

```mermaid
graph TD
    A[NetworkManager Singleton] --> B{MultiplayerPeer Interface}
    B --> C[ENetMultiplayerPeer\nLocal / Dev / LAN]
    B --> D[SteamMultiplayerPeer\nGodotSteam Integration]
    A --> E[Multiplayer API\nRPCs / Spawning / Sync]
```

**Key rule:** Swap the peer at lobby/matchmaking time. Everything above it is identical.

---

## Layer 2: System Architecture Overview

```mermaid
graph TD
    subgraph Server
        S1[GameServer\nAuthority Node]
        S2[PlayerManager]
        S3[WorldState\nSimulation Loop]
        S4[HitValidation]
        S5[InputBuffer]
    end

    subgraph Client
        C1[LocalPlayer\nInput Collection]
        C2[ClientPrediction]
        C3[ReconciliationSystem]
        C4[EntityInterpolation]
        C5[HUD / UI]
    end

    C1 -->|Input Packets via RPC| S5
    S5 --> S3
    S3 --> S4
    S3 -->|Authoritative State via RPC| C3
    C3 --> C2
    C2 --> C4
```

---

## Layer 3: The Game Loop — Tick-Based Simulation

Everything runs on a **fixed tick rate** (30Hz recommended starting point), independent of render FPS. The physics tick in Godot maps naturally to this via `_physics_process`.

```mermaid
sequenceDiagram
    participant Client
    participant Server

    Note over Client: Render Frame (60+ fps)
    Note over Client: Physics Tick (e.g. 30Hz)

    Client->>Client: Collect Input
    Client->>Client: Apply Prediction (move locally)
    Client->>Server: send_input(tick, input_data)

    Server->>Server: Buffer input
    Server->>Server: Process tick — apply inputs, run physics
    Server->>Server: Validate hits
    Server->>Client: send_world_state(tick, state_snapshot)

    Client->>Client: Reconcile prediction vs server state
    Client->>Client: Interpolate other entities
```

**Tick rate considerations:**
| Tick Rate | Bandwidth | Feel | Use Case |
|-----------|-----------|------|----------|
| 20 Hz | Low | Sluggish | MMO, survival |
| 30 Hz | Medium | Good | Starting point for FPS |
| 60 Hz | High | Crisp | Competitive FPS |
| 128 Hz | Very High | Pro | CS2-tier |

---

## Layer 4: Client-Side Prediction & Reconciliation

What makes the game _feel_ responsive despite latency. Without prediction, every local action has your ping as a delay.

```mermaid
flowchart LR
    A[Input Collected\nTick N] --> B[Apply Locally\nImmediately]
    A --> C[Send to Server]
    B --> D[Store in\nInput History Buffer]
    C --> E[Server Processes\nTick N]
    E --> F[Server State\nSnapshot Received]
    F --> G{Local state\nmatches server?}
    G -- Yes --> H[All Good]
    G -- No --> I[Rollback to\nServer State]
    I --> J[Replay buffered\ninputs from N onward]
    J --> H
```

**Critical rule:** Store every input sent, keyed by tick number. When the server corrects you, re-simulate from that tick forward using stored inputs.

### Reconciliation Threshold

Don't reconcile on every tiny floating point difference. Define a **correction threshold** (e.g. >5cm position delta) to avoid constant snapping on minor discrepancies.

---

## Layer 5: Entity Interpolation (Remote Players)

Local character uses prediction. Everyone _else_ is rendered slightly in the past (1–2 ticks) to smooth between received state snapshots.

```mermaid
flowchart TD
    A[Receive State Snapshots\nfrom Server] --> B[State Buffer\nRing Buffer of snapshots]
    B --> C[Interpolation System]
    C --> D{Current render time\nvs snapshot timestamps}
    D --> E[Lerp/Slerp between\ntwo surrounding snapshots]
    E --> F[Render Entity\nat interpolated position]
```

**Interpolation delay:** Typically `1 / tick_rate * 2` seconds behind present. This is the tradeoff between smoothness and "liveness."

---

## Layer 6: Hit Registration — Lag Compensation

The hardest part of an FPS. Clients shoot at where they _saw_ an enemy (in the past due to interpolation). The server rewinds world state to that moment to validate fairly.

```mermaid
sequenceDiagram
    participant Client
    participant Server

    Client->>Server: fire_weapon(tick, aim_direction, client_time)
    Server->>Server: Look up world snapshot at client_time
    Server->>Server: Rewind enemy positions to that snapshot
    Server->>Server: Raycast against rewound hitboxes
    Server->>Server: Apply damage if hit
    Server->>Client: hit_confirmed(target_id, damage) or miss
    Server->>AllClients: broadcast_effect(position, type)
```

**Lag compensation cap:** Set a max rewind window (e.g. 300ms). Players with higher latency than this cap are penalised — prevents abuse of extreme lag.

---

## Layer 7: Node & Scene Structure

```mermaid
graph TD
    Root --> AutoLoads
    AutoLoads --> NM[NetworkManager\nPeer management]
    AutoLoads --> GM[GameManager\nSession state]
    AutoLoads --> SM[SteamManager\nOptional]

    Root --> GameWorld
    GameWorld --> Map[Map / Level]
    GameWorld --> PlayerContainer[PlayerContainer\nDynamic spawns]
    PlayerContainer --> LP[LocalPlayer\nWith prediction]
    PlayerContainer --> RP1[RemotePlayer_1\nInterpolated ghost]
    PlayerContainer --> RP2[RemotePlayer_2\nInterpolated ghost]
    GameWorld --> ProjectileContainer
    GameWorld --> EffectsContainer
```

---

## Layer 8: Data Structures — Wire Format

Keep packets **small and fixed-width** where possible. Bandwidth is your primary constraint.

```mermaid
classDiagram
    class InputPacket {
        +int tick
        +Vector2 move_dir
        +Vector2 look_dir
        +bool jump
        +bool fire
        +bool ads
        +int weapon_slot
    }

    class StateSnapshot {
        +int tick
        +Array~PlayerState~ players
        +Array~ProjectileState~ projectiles
    }

    class PlayerState {
        +int peer_id
        +Vector3 position
        +float yaw
        +float pitch
        +int health
        +int ammo
    }

    StateSnapshot --> PlayerState
```

**Optimisation notes (for later):**

- Start with full snapshots. Optimise to delta compression once stable.
- Quantise floats — positions don't need full 32-bit precision over the wire.
- Consider bit-packing booleans in `InputPacket`.

---

## Key Design Decisions

### Tick Rate

Start at 30Hz. It's a practical balance of bandwidth and responsiveness. Design the system so tick rate is a single constant — don't bake it into logic.

### Snapshot Strategy

Start with **full state snapshots**. Delta compression is a significant optimisation but adds complexity. Reach for it once the system is working.

### Interest Management

Once you exceed ~8 players or have large maps, the server should only send state for entities _near_ each client. Design `PlayerManager` to support spatial filtering from the start, even if not implemented initially.

### Peer ID vs Game ID

Don't use Godot's `peer_id` as your in-game player identifier. Wrap it in a `GamePlayer` object. This makes reconnection handling and Steam lobby integration significantly cleaner.

### Projectile Authority

- **Hitscan weapons** (instant): handled entirely server-side, lag compensated.
- **Projectile weapons** (travel time): simulate on client for visual feedback, server owns actual state and collision.

---

## Recommended Build Order

| Phase | Focus                                                    | Status      |
| ----- | -------------------------------------------------------- | ----------- |
| 1     | `NetworkManager` with ENet — host/join, peers connecting | ✅ Complete |
| 2     | Fixed tick loop on server + client                       | ✅ Complete |
| 3     | Raw input sending (no prediction) — feel the latency     | ✅ Complete |
| 4     | Server-side movement + state broadcast                   | ✅ Complete |
| 5     | Client prediction for local player                       | ✅ Complete |
| 6     | Reconciliation                                           | ✅ Complete |
| 7     | Remote player interpolation                              | ✅ Complete |
| 8     | Weapon firing (server-side only)                         | ✅ Complete |
| 9     | Lag compensation for hit registration                    | ✅ Complete |
| 10    | Swap in GodotSteam peer                                  | ✅ Complete |
| 11    | Core gameplay loop — health, damage, death, respawn      | ✅ Complete |
| 12    | Player controller — yaw-relative movement, mouse look   | ✅ Complete |
| 13    | HUD — crosshair, health, hit marker, kill feed           | ✅ Complete |
| 14    | Lobby browser (Steam)                                    | ✅ Complete |
| 15    | Player model & animations                                | 🔲 Planned  |
| 16    | Weapon system — multiple weapons, ammo, reload           | 🔲 Planned  |
| 17    | Game mode — round logic, scoring, win conditions         | ✅ Complete |
| 18    | Map — proper level replacing test scene                  | 🔲 Planned  |
| 19    | Audio — footsteps, gunshots, hit sounds, ambient         | 🔲 Planned  |
| 20    | Visual effects — muzzle flash, impact particles, death   | 🔲 Planned  |
| 21    | Reconnection handling                                    | 🔲 Planned  |
| 22    | Interest management — spatial filtering for large maps   | 🔲 Planned  |

---

## Areas to Drill Into

- [x] NetworkManager implementation — peer lifecycle, host/join/disconnect
- [x] Tick loop — `_physics_process` setup, tick counter, input buffering
- [x] InputPacket serialisation — packing and sending efficiently
- [x] Prediction system — movement replication, the reconciliation loop
- [x] Snapshot system — ring buffer design, interpolation math
- [x] Lag compensation — rewind system, hit validation pipeline
- [x] Steam integration — GodotSteam lobby flow, peer swap

---

## Phase 14: Lobby Browser (Steam)

Allow players to discover and join games without manually sharing lobby IDs.

**Architecture:**
- Host calls `Steam.SetLobbyData()` to tag the lobby with game version, map name, and current player count before marking it public
- Browser calls `Steam.RequestLobbyList()` with filters (game version match at minimum), then displays results from the `LobbyMatchList` signal
- Each row shows player count, map name, and host display name (via `Steam.GetFriendPersonaName()`)
- Selecting a row calls `NetworkManager.Join(lobbyId)` — no other changes needed downstream
- Lobby data refreshes periodically (every ~10s) so player counts stay current
- Friend lobbies should appear at the top of the list regardless of filters

**Key decision:** lobby metadata is stored as Steam lobby key/value pairs — not in a separate server or database. This keeps the system fully peer-to-peer.

---

## Phase 15: Player Model & Animations

Replace the debug capsule with a proper first-person / third-person character.

**Architecture:**
- First-person arms mesh is a direct child of Camera3D — never visible to other players, always rendered on top (depth-clear or separate render layer)
- Third-person full body mesh is on the Player node — visible to all other peers, hidden for the local player's own view
- Rotation: Player node rotates with yaw only. Camera + FP arms rotate with pitch only. TP body uses an `AnimationTree` blend driven by yaw delta and move speed
- Animation state machine on the server is authoritative: walk/idle/death states are driven by `PendingMoveDir` magnitude and `IsDead`
- Client-side: TP body animations are driven locally from interpolated position delta — no RPC needed for animation state

**Key decision:** animation state is not networked explicitly. Clients derive it from position data they already receive each tick.

---

## Phase 16: Weapon System

Multiple weapons with distinct feel, ammo, and reload.

**Architecture:**
- `Weapon` resource (not node) defines: damage, fire rate, max ammo, reload time, hitscan vs projectile, spread
- Each `Player` holds a `currentWeapon` index and `ammo[]` array — both server-authoritative
- Fire rate enforced server-side: `GameServer.ProcessFire` checks ticks since last shot against weapon fire rate before applying damage. Client can request fire every tick but server gates it
- Ammo decrements server-side on confirmed fire; reload starts a server timer that restores ammo
- Weapon switch is an input flag sent in the input packet alongside move/look
- Clients receive current ammo counts via a reliable RPC on weapon events (fire, reload start, reload complete) — not every tick
- Hitscan weapons go through the existing lag-compensated raycast pipeline. Projectile weapons will need a separate simulation loop (Phase 16b)

**Key decision:** weapon data lives in `Resource` assets, not hardcoded. Balancing tweaks require no code changes.

---

## Phase 17: Game Mode — Round Logic & Scoring

Structured match flow: lobby → countdown → round → end screen → return to lobby.

**Architecture:**
- `GameMode` is a server-only node in the game scene. Clients receive state via reliable RPCs only on transitions (round start, round end, score update)
- States: `Warmup → Active → RoundEnd → Intermission → (next round or lobby)`
- Score is tracked server-side as `Dictionary<int, int>` (peerId → kills). Sent to all clients on every kill via the existing `PlayerKilled` RPC
- Win condition checked server-side after every kill: first to N kills or team score limit
- `RoundEnd` RPC carries the final scoreboard. Clients display an end screen overlay
- Respawn behaviour changes per game mode: in a round-based mode, dead players may wait until next round rather than auto-respawning

**Key decision:** game mode logic is fully server-authoritative. Clients are never told what the win condition is — they just receive events.

---

## Phase 18: Map

Replace the test scene with a proper playable level.

**Architecture:**
- Level is a standalone `.tscn` loaded by `GameServer` at match start. `GameServer` holds a `[Export] PackedScene LevelScene` and instances it into the game world
- Spawn points are `Marker3D` nodes in the level scene tagged with group `"spawn_point"`. `GameServer.SpawnPlayer` finds them via `GetTree().GetNodesInGroup()` rather than hardcoded positions
- Navigation mesh is baked in the editor and saved with the level — no runtime baking
- Collision layers: world geometry on layer 1, players on layer 2. Raycasts for hit detection exclude layer 2 selectively to avoid hitting the shooter

**Key decision:** spawn points are scene data, not code constants. Adding or moving spawns requires no script changes.

---

## Phase 19: Audio

Spatial sound for all game events. Latency-tolerant — audio is cosmetic, never authoritative.

**Architecture:**
- Footstep sounds triggered client-side from local position delta each physics tick — no RPC
- Gunshot sound played immediately on fire input for local player (before server confirmation). For remote players, played when their `ClientReceiveHit` or fire animation triggers
- Hit sounds played from the `HitConfirmed` signal position — `AudioStreamPlayer3D` instantiated at the hit point and auto-freed after playback
- Separate audio buses: SFX, UI, Music. Each independently volume-controlled via settings
- No positional audio for HUD events (hit marker, kill feed) — use 2D audio bus

**Key decision:** audio is always client-side and cosmetic. Server never sends audio events.

---

## Phase 20: Visual Effects

Muzzle flash, bullet impacts, death effects. All client-side and cosmetic.

**Architecture:**
- `VfxManager` autoload (or singleton node in game scene) owns pre-allocated pools of `GPUParticles3D` nodes for each effect type
- Effects triggered from existing signals: muzzle flash on fire input, impact spark from `HitConfirmed.hitPosition`, blood/death effect from `PlayerKilled`
- Object pooling: effects are not instantiated at runtime — they are reset and replayed from the pool to avoid allocation spikes
- Decals (bullet holes) placed at `hitPosition` with a max count cap and FIFO eviction

**Key decision:** VFX is entirely decoupled from game logic. Disabling all VFX has zero effect on gameplay.

---

## Phase 21: Reconnection Handling

Allow a disconnected player to rejoin a match in progress.

**Architecture:**
- On disconnect, server keeps the player's node alive for 30s (grace period) with a `disconnected` flag instead of immediately calling `QueueFree`
- Reconnecting peer sends a `RequestRejoin(previousPeerId)` RPC. Server validates via Steam ID match and reassigns the existing player node to the new peer ID
- Full state sync on rejoin: server sends current health, position, ammo, and score via reliable RPCs immediately after reassignment
- If grace period expires before reconnect, the slot is freed normally

**Key decision:** player identity is tied to Steam ID, not Godot peer ID. This makes reconnection unambiguous even if the peer ID changes.

---

## Phase 22: Interest Management

Limit state broadcast to only nearby/relevant entities. Required once player count or map size grows.

**Architecture:**
- `GameServer._PhysicsProcess` builds per-peer send lists rather than a single global `ClientReceiveState` broadcast
- Relevance determined by distance: entities within `InterestRadius` (e.g. 80m) are always included. Entities outside are skipped unless they recently fired or took damage (event-driven override)
- `ClientReceiveState` RPC signature stays the same — clients simply stop receiving updates for players who are out of range and hold their last known position
- Interest radius is a tunable constant, not per-player — keeps the server logic simple

**Key decision:** start with a single global interest radius. Per-player tuning and prioritisation (update rate scaling with distance) are follow-on optimisations.
