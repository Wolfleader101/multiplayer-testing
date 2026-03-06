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

| Phase | Focus                                                    |
| ----- | -------------------------------------------------------- |
| 1     | `NetworkManager` with ENet — host/join, peers connecting |
| 2     | Fixed tick loop on server + client                       |
| 3     | Raw input sending (no prediction) — feel the latency     |
| 4     | Server-side movement + state broadcast                   |
| 5     | Client prediction for local player                       |
| 6     | Reconciliation                                           |
| 7     | Remote player interpolation                              |
| 8     | Weapon firing (server-side only)                         |
| 9     | Lag compensation for hit registration                    |
| 10    | Swap in GodotSteam peer                                  |

---

## Areas to Drill Into

- [ ] NetworkManager implementation — peer lifecycle, host/join/disconnect
- [ ] Tick loop — `_physics_process` setup, tick counter, input buffering
- [ ] InputPacket serialisation — packing and sending efficiently
- [ ] Prediction system — movement replication, the reconciliation loop
- [ ] Snapshot system — ring buffer design, interpolation math
- [ ] Lag compensation — rewind system, hit validation pipeline
- [ ] Steam integration — GodotSteam lobby flow, peer swap
