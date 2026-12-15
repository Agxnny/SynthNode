# SynthNode runtime protocol, version 1

Status: implemented in prototype 0.1.0 (`src/protocol`, `src/runtime/synthnode/lib`), proposed for owner acceptance.

The protocol connects the in-game kernel to SynthNode Desktop over a WebSocket at `ws://127.0.0.1:12526/runtime` (loopback only). The game's official Remote API (port 12525) is a separate channel. SynthNode uses it only for file deployment and RAM measurement.

All messages are UTF-8 JSON objects with a `type`, and at most 262,144 characters. Field names are camelCase. Every value received from the game is validated before use; display strings are sanitised and clipped.

## 1. Handshake

```
desktop → runtime  {"type":"challenge","connectionId":<24 hex>,"nonce":<32 bytes b64>,
                    "desktop":{"installId":<32 hex>,"systemId":"MAIN-PC","version":"0.1.0"},
                    "protocol":1,"minProtocol":1,"maxProtocol":1}
runtime → desktop  {"type":"hello","protocol":1,
                    "runtime":{"gameInstallId":<32 hex>,"systemId":"GAME-1A2B3C","instanceId":<32 hex>,
                               "version":"0.1.0","pid":2,"startedAt":<ms>},
                    "game":{"version":"3.0.2","commit":"5b36fe2","platform":"Browser"},
                    "keyId":<16 hex>,"clientNonce":<32 bytes b64>,"mac":<b64>,
                    "lastShutdown":{...} | null}
desktop → runtime  {"type":"auth_ok","proof":<b64>}
                 | {"type":"pairing_required","message":...}           then close 1000
                 | {"type":"auth_failed","code":...,"message":...}      then close 4001
                 | {"type":"error","code":"protocol_unsupported",...}   then close 4002
```

Before `auth_ok`, the desktop accepts nothing but one `hello` within 10 s. Any other message is answered with `{"type":"error","code":"unauthenticated"}` and close code 4003.

### Transcript and keys

```
transcript(label) = label \n connectionId \n serverNonce \n clientNonce \n desktopInstallId \n
                    gameInstallId \n instanceId \n keyId \n protocol
mac   = HMAC-SHA256(pairingKey, transcript("synthnode/auth/runtime/v1"))   (runtime → desktop)
proof = HMAC-SHA256(pairingKey, transcript("synthnode/auth/desktop/v1"))   (desktop → runtime)
keyId = hex(SHA-256("synthnode/key-id/v1" || pairingKey))[0..16]
sessionKey = HKDF-SHA256(ikm = pairingKey, salt = serverNonce || clientNonce,
                         info = "synthnode/session/v1\n" connectionId \n desktopInstallId \n gameInstallId \n instanceId, 32 bytes)
```

The runtime checks `proof` with a constant-time comparison and closes the connection if it is wrong. Each challenge is single-use and expires after 15 s. The desktop remembers recent client nonces and rejects any reuse.

The pairing key is 32 random bytes. It is shown once as RFC 4648 base32 (52 characters, groups of four). Non-canonical encodings are rejected.

Shared test vectors in `tests/vectors/protocol-v1.json` are checked by both implementations.

## 2. Authenticated frames

After authentication, every message in both directions is a frame:

```
{"v":1,"s":<seq>,"m":HMAC-SHA256(sessionKey, dir \n seq \n b),"b":"<body JSON as a string>"}
dir = "d2r" (desktop → runtime) or "r2d" (runtime → desktop); seq starts at 1, strictly increasing per direction
```

A frame with a bad MAC, wrong version, or a sequence number not above the last accepted one ends the session (close 4003).

## 3. Desktop → runtime bodies

| type | fields | effect |
|---|---|---|
| `plan` | `id`, `session` (= connectionId), `expiresAt` (ms), `steps[1..400]`, `onFailure` | Validate, then `ns.exec` each step. Reply with a per-step result. |
| `control` | `id`, `action`: `run` \| `pause` \| `stop` | Change the automation state. `stop` kills all owned jobs. |
| `cancel` | `id`, `jobIds[]` | Kill those owned jobs. |
| `reap` | `id`, `pids[]` | Kill SynthNode processes left by an earlier instance. Only pids seen by a probe in this instance, with a SynthNode file and job tag. |
| `query` | `id` | Report automation state, jobs and last shutdown. |
| `identity.set` | `id`, `systemId` | Change the game display ID. |
| `panel` | `id`, `show` | Start (restart) or close the in-game panel. |
| `pairing.rotate` | `id` | Generate a new key and print its code in the Terminal; the session ends. |
| `hb` | `t` (ms), `rtt` | Heartbeat, every 1 s. |

**Plan step:**

```
{"id":"s0","script":"w.weaken","host":"n00dles","threads":12,"target":"n00dles","delayMs":0,"maxMs":200000}
```

`script` must be one of the allowlisted ids:

| id | kind |
|---|---|
| `w.hack`, `w.grow`, `w.weaken` | workers |
| `a.root` | agent; uses `hosts[]` |
| `p.network`, `p.state`, `p.reset` | probes |
| `p.target` | probe; uses `target` |

The kernel maps the id to a fixed file and builds the arguments `[resultPort, jobId, target, additionalMsec]` itself.

Plans are refused if any of these hold:
- The session is stale.
- The plan has expired.
- An id is unknown.
- The host, target or thread count is invalid.
- A probe is asked to run with more than 1 thread.
- A non-probe step arrives while automation is paused or stopped.

**Idempotency.** Replies are cached by message `id` (last 256). A repeated `id` gets the cached reply with `"duplicate":true`, and the command is not run again.

## 4. Runtime → desktop bodies

| type | fields |
|---|---|
| `reply` | `id`, `status` (`ok` \| `failed` \| `rejected`), `at`, `data`, `error {code, message}`, `duplicate` |
| `job` | `jobId`, `script`, `host`, `threads`, `planId`, `stepId`, `kind` (`done` \| `lost`), `ok`, `data`, `error`, `at` |
| `state` | `at`, `automation`, `jobs`, `jobsByKind`, `kernelRam`, `uptimeMs`, `panelPid`, … (every 5 s) |
| `hb_ack` | `t` (echo), `at` |
| `error` | `code`, `message` |

The job id format is `sn-<first 8 hex of instanceId>-<n>`; it is also the second script argument. That is how probes recognise SynthNode processes in `ps`.

## 5. Ports inside the game

- **Result port** (7601): workers, probes and agents write `{sn:1, jobId, kind, ok, data, error}` with `tryWrite`, retrying when the port is full (`write` would evict the oldest entry). The kernel drains the port and accepts only items for jobs it launched.
- **Status port** (7602): the kernel's cached status, written every second and read with `peek` by `panel.js`. It is marked `ended` on exit.

## 6. Connection loss

| Side | Detection |
|---|---|
| Runtime | No frame from the desktop for 5 s, or a socket close or error. It fails closed: automation is stopped and every owned job is killed. The `lastShutdown` timing goes into the next `hello`. |
| Desktop | No frame for 5 s, or socket close. Pending plans are invalidated and the runtime is shown as lost. |

Reconnect backoff starts at 0.5 s and doubles up to 10 s, with jitter (each delay is 50–100 % of the step). While pairing is required the runtime retries every 3 s. After 3 authentication failures it retries every 30 s. Close code 4009 (duplicate runtime) uses normal backoff.
