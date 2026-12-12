# Chat log: one line per chat message

`[ChatLog] Enabled = true` (off by default; needs a restart) makes the server write every chat message to `<world>.chat.log`, next to the world save (the same folder as `<world>.guard.log` and `<world>.deaths.log`): UTF-8 without a byte order mark, LF, appended, one JSON object per line. A program outside the game (a bot that relays the chat to Discord, say) reads the file. Nothing is dropped or changed, and the BepInEx log gets no line per message (only one line at start: `Chat log: on, whispers not written`, and a warning if the file cannot be written). With the key off, no patch is applied and nothing runs.

`[ChatLog] Whispers` (default `false`): whispers are written only when it is `true`.

## The line

```json
{"time":"2026-12-12T16:05:58Z","player":"Ulf","id":"<account id>","type":"shout","text":"hello"}
```

| key | meaning |
|---|---|
| `time` | UTC |
| `player` | the name of the character the connection plays with, as the server holds it. Not the name inside the message, which the player's game chooses for each message |
| `id` | the account id, as the guard log and the death log write it |
| `type` | `say`, `shout` or `whisper` |
| `text` | what was written, trimmed and cut to 500 characters (a pair of UTF-16 units that make one character is never split), escaped as JSON |

## What the server sees

The game sends a chat message from the player's own game: *say* and *whisper* as the routed RPC `Say` to the sender's own character, *shout* as the routed RPC `ChatMessage` with no target object; `ChatMessage` with type 3 and no text is a map ping and is not chat. The server reads these as they pass through it. The sender is the connection the message came on, never the sender id inside the message; a `Say` that is not aimed at the connection's own character is ignored, and so are texts that are empty or blanks and types other than the three above.

- **Copies.** Where the game has a relations provider, the sender's game sends one copy to each recipient instead of one to everybody, so the same message passes through the server several times. The same text of the same player and the same type within 2 seconds counts once. (Someone who really types the same line twice within two seconds gets one line.)
- **What the server cannot see.** A message the sender's game does not send through the server: a player who is alone on a platform with a relations provider may send it to nobody, and then there is no copy to read. Nothing here knows who received a message. A modified game can send any text under its own account, or none.
- **Growth.** The file only grows; rotate or trim it yourself (the server appends to the name each time, so moving it away is safe).

## A reader must treat the text as untrusted

`text` and `player` are what a player typed and what a player named their character: they may hold anything, including `@everyone`, links, mark-up of the game (`<color=red>`), or text made to look like another line or another person. The JSON is escaped, so a name or text cannot break out of its line; what the reader does with the words is its own business (a Discord bot should switch mentions off and escape its own mark-up).
