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
- **What the server cannot see.** A message the sender's game does not send through the server: a shout is sent to each other player of the sender's player list, one message each, so a player who is alone on the server sends it to nobody and there is no copy to read (seen with a Steam client, game 1.0.32), unless `[ChatLog] AloneEntry` is set (below). Nothing here knows who received a message. A modified game can send any text under its own account, or none.
- **Growth.** The file only grows; rotate or trim it yourself (the server appends to the name each time, so moving it away is safe).

## A player who is alone: `[ChatLog] AloneEntry`

`[ChatLog] AloneEntry` (empty by default: off; only with `[ChatLog] Enabled`) is a name, say `Discord`. While at most one entry of the player list has a character (a player still choosing a character or loading does not count), every player list the server sends gets one more entry at its end: that name (at most 40 characters, `<` and `>` dropped), a user id `Chat_<number>` and a character id that belongs to no connection. The lone player's game then sends its shout to that entry as to another player; the server passes it on to nobody, since no connection has that id, and the chat log gets its line. Once a second player has a character the entry goes from the lists, and a shout passes through the server on its way to the other player anyway. The value is read each time a list is sent.

What players see and what the game makes of it:

- In the menu's player list (Esc, Players) the entry is a row of its own, under the player and the server: the name, the user id in small grey letters, a globe icon, and the game's buttons to report and to mute it (seen with a Steam client, game 1.0.32). It has no position, so it is not on the map.
- The game counts it as a player where it counts the list: a creature drop marked one per player gives one piece more to a player who is alone. In game 1.0.32 these are three: Bonemass's Wishbone, the Elder's Swamp key and the Queen's drop.
- The game's own shout when a player arrives ("I have arrived!") is a shout like any other: with the entry it is in the chat log for a lone player too, as it already is when two players are on.

Nothing else changes: a say and a whisper never needed it (the server always sees them), and with the key empty or `[ChatLog] Enabled` off the lists are the game's own.

## A reader must treat the text as untrusted

`text` and `player` are what a player typed and what a player named their character: they may hold anything, including `@everyone`, links, mark-up of the game (`<color=red>`), or text made to look like another line or another person. The JSON is escaped, so a name or text cannot break out of its line; what the reader does with the words is its own business (a Discord bot should switch mentions off and escape its own mark-up).

# Chat in: lines from outside shown as chat

`[ChatIn] Enabled = true` (off by default; needs a restart) is the other direction: the server reads `<world>.chat.in`, in the same folder, and shows every line a program appends to it to all players as chat of the name the line gives. It is how a bot brings chat from Discord or from another game into the game. The two keys are independent; a line shown this way is not written to `<world>.chat.log`, so a relay that reads one file and writes the other cannot loop through the server. With the key off nothing runs; there is no patch either way. One line at start: `Chat in: on, ...`.

## The line

```json
{"name":"Ann [Discord]","text":"hello from outside"}
```

UTF-8, one JSON object per line, ended by a line feed; append to the file, do not rewrite it. `name` and `text` are both needed and both strings; other keys are passed over. The server looks at the file once a second and reads what was added since. What the file already held when the server started is skipped (it was meant for an earlier run), a file that got shorter is read from its start, a line with no line feed yet waits for it. A line that is not such an object is skipped with a warning in the BepInEx log (never with its text). The file only grows; trim it yourself while the server is down, or empty it at any time.

| | |
|---|---|
| `name` | shown as the speaker: at most 40 characters. Put where the message comes from into it (`Ann [Discord]`), so nobody takes it for a player |
| `text` | at most 256 characters, one line |
| both | `<` and `>` are dropped (the game would read them as mark-up); control characters, line breaks and direction overrides become a blank; a line with nothing left is not shown |
| rate | at most 5 lines a second; up to 100 wait their turn, beyond that the oldest are dropped (with a warning) |

## What players see

A line in the chat window like a player's: `Ann [Discord]: hello from outside`, white and as written, wherever the player is. For a few seconds the game also shows the text at the edge of the screen, as it does for somebody who speaks out of sight. With `[ChatIn] Shout = true` the line is a shout instead: `Ann [Discord]: HELLO FROM OUTSIDE`, which the game writes in yellow and in capitals. No pin on the map either way: only a shout can make one, and this one comes from a point far outside the world. Vanilla clients, nothing to install.

How it is done, for whoever wonders about the player list: since 1.0 the game takes the name of a chat line from its own player list, by the user id the message carries, and shows no line for a user id it does not know. So each line is sent as a pair: a player list with the real players and one more entry (the name, a user id no account has, no character, no position), and right after it the message. The game's next player list, two seconds later at most, is the real one again. For those two seconds a player who opens the list of players may see the extra name. The server's own list and the world's player history never hold it.

## Who may write the file

Whoever can write `<world>.chat.in` can speak in the game under any name, including a player's. Keep the folder as private as the world save itself, and let the program that writes it put its own label into every name. Like the chat log's reader, the writer deals in other people's words: it should cut what it does not want in the game before it writes the line (the server only makes the line safe to show; it does not judge what it says).
