// SteamAutoPress 1.2.1 (SharpPluginLoader 2.0.0, Monster Hunter World: Iceborne 15.23, build 421810).
//
// 1.2.0, FuelMultiplier (10 by default = the game as it is): the game's "x10 fuel" choice (save slot byte slot+0x26A548
// = 1) reads its multiplier from the table exe+0x3E96978 = {1, 10} (int32 x 2, in .data, not save data). Six functions
// read it, each time anew: the fuel cost 10 x m (exe+0x5C9900), the fuel check (exe+0x5C9FF0), count x m of a reward
// (exe+0x5C9430; kinds 4 and 6 stay x1), DrawLane (exe+0x5C99E0) and the jackpot multiplier (exe+0x5C99B0: the jackpot
// draws 2 m + 8 times, rank 5 x m, then the kind 4 unlocks, then rank 6 x1 about m times). While the plugin is on, the
// second entry of that table is set to FuelMultiplier (1 .. 1000), so with the game's x10 choice each round costs
// 10 x FuelMultiplier fuel and gives FuelMultiplier times the items, by the game's own code. Rewards above the item box's
// 9999 are turned into money by the game (sell price x the rest, capped at 99,999,999) as with x10.
//   - Changed (written or set back) only between rounds: in the states 4, 5, 10 and 11 (each checks the fuel for the next
//     round and moves to 6 within one game update, so a state seen by the plugin has not done that yet), 10 and 11 only
//     with no jackpot pending (cs+0x4A0 == 0), and outside the rounds (0..3, 13, 14, sFacility 0). Never in 6..9 or 12.
//     So the fuel check, the payment, the lanes and any jackpot of one round always see the same value (the jackpot
//     fixes 2 m + 8 draws at its start and re-reads m at every draw). A new value is written once it has stayed for 0.3 s.
//   - Set back to 10 when the plugin turns off (key, menu, any stop), FuelMultiplier is set to 10, the Steamworks is left
//     and at unload, at the next such state (OnUpdate tries every frame; one log line while it waits). Only when the
//     table still holds the value written. Unloaded in the middle of a round: left as it is and logged (the next load
//     of this plugin or closing the game sets it back). MultTick and RestoreMult share one lock.
//   - Start check: the six table reads (five lea at exe+0x5C991F, 0x5C9B7C, 0x5C99CF, 0x5CA015, 0x5C944A) point to the
//     table, and the table is {1, 10}. {1, 2..1000} at load is taken as left by an earlier load of this plugin in the
//     same process (the game never writes it): it is set back to 10 when allowed. Anything else: not used.
//   - The plugin's own fuel checks (AutoRestart, the round line) and the item log check read the table each time.
//   - JackpotPace works up to 2 x 1000 + 8 draws (1.1.2: 1000).
//   - Above 18 only when no reward table has more than 36 different ids of rank 4 and 6 (MultCap): the Steamworks screen's
//     list of the jackpot items has 36 slots and no size check. Else at most 18, logged and shown on the overlay.
//   - At unload (may run on another thread) it is set back only outside the rounds (0..3, 13, 14, sFacility 0).
// 1.2.1: QuietRankSixDraws (default true). With x1000 the
//   jackpot has about 1,000 rank-6 draws (King Armor Sphere x1 each); each queued a pop-up, and the 19 pop-ups (0.25 s each)
//   held the draws: 13 s and 16 s with FastDrawSeconds 0. A hook on the screen's pop-up list function (exe+0xAD33B0, its
//   only caller the GUI event +0x664D90) leaves out kind-6 entries while the plugin is on, the game's x10 fuel choice is selected and
//   the table holds a multiplier above 10 that this plugin wrote. The items are given before (in +0x6661B0); only the pop-up and its sound are left out. With FastJackpot and
//   FastDrawSeconds 0 that is one draw a frame: about 8 s at 135 frames a second (else the game's 0.4 s or
//   FastDrawSeconds between draws, without the pop-ups). The hook is set up at load only when the start bytes are as expected.
//
// Plays the Steamworks minigame from inside the game: it gives the game the right key for each step of a round, skips
// the jackpot movie and starts the next run of rounds after a jackpot. The idea comes from AutoSteamApp ("Automatic
// Steam Works"), a separate tool that presses the keys from outside the game. No code of it is used, and this plugin
// sends no real key presses (no SendInput).
//
// It uses the game's own code paths:
//   1. keys: ONE byte, cs+0x483 = answer[step], the game's own one-key buffer, which the key step of a round reads
//      like a real key press (see below);
//   2. SkipResults: in the jackpot movie, the two steps the game runs when the skip key is pressed: the skip flag
//      [stage+0x438] = 1 and the fade-out call (fade object + 0x38, the game's fade time 0.15 s, 0), under the same
//      conditions as the game (movie step 2, [sMhGUI+0x146CA] == 0, not in the last 10 frames, flag 0). The game itself
//      then jumps to the last frame when the fade is done and ends the movie as it does after a natural end;
//   3. AutoRestart: after a jackpot ended the run of rounds (state 12 -> 4 -> 5, gauge 0), the steps the game runs when
//      the start key is pressed in state 5: cs+0x46C = cs+0x464 (FastJackpot: see below), cs+0x444 = 6, the
//      "snd_unique_steam_start" sound event and the start event, under the same conditions as the game (state 5,
//      cs+0x46C <= 0, cs+0x470 <= 0, cs+0x48D != 1, the input gate of the Steamworks GUI, enough fuel or modes 1..3).
// Every reward is still given by the game's own payout (state 9 -> 10) and jackpot code (state 12). No state from 9 to
// 14 is written; only the jackpot movie's own skip flag is (step 2), and, in the fast mode below, the waits it lists.
//
// Fast mode (1.1.0). Four parts, each with its own setting (all on by default) and its own start check: a part whose
// check fails is not used (logged once) and pressing still works. A part writes only while the plugin is on, only after
// its check passed and the values it changes are what the game itself puts there, and never while [sFacility] is 0.
// With SoloOnly, a part writes only while the player is solo (see SoloOnly below).
// None of them changes what a round costs or gives: the fuel, the rewards, the gauge, the jackpot, the bonus time and
// every random draw stay in the game's own code. They only shorten how long the game waits.
//   1. FastWaits: the six wait times that the constructor of cSteamControl writes and that the game copies into the input
//      lock cs+0x46C (cs+0x454 0.25 s after a key, +0x458 0.35 s before the first key, +0x45C 0.35 s and +0x460 0.40 s,
//      the same two while the input 5 (pad) / 0x59 (keyboard) is on, +0x464 0.5 s after the start key, +0x468 0.1 s after
//      the result) are each set to the shorter of FastWaitSeconds (0 .. 0.25, default 0) and the game's own value (a wait
//      the game makes shorter than FastWaitSeconds is left as it is), once per Steamworks object and only when all six still
//      hold the constructor's values (anything else: another mod, not used). The game then uses the shorter wait itself;
//      the countdown and its clamp at 0 are its own. They are set back to the constructor's values when the plugin turns
//      off (key, menu, any stop), when the minigame leaves the states 4..12 (leaving the Steamworks), when FastWaits is
//      switched off and when the plugin is unloaded, only while [sFacility] + 0x348 is still the object written to, its
//      vtable is cSteamControl's, and only the waits that still hold the value written. While [sFacility] is 0 nothing is
//      written and the object written to is remembered: when it is seen again at the same place, the waits that still
//      hold the values written are set back (or, while FastWaits is in use, kept as written). They are not save data,
//      and the game writes its own values again whenever it builds the object. While they are short, rounds pressed by
//      hand are faster too.
//   2. FastJackpot: after a round this plugin pressed, the 1 s wait of state 11 (cs+0x474, before a jackpot and before
//      a bonus-time change) is set to 0, and in the jackpot the wait between two draws (cs+0x494, 0.4 s) is set to
//      FastDrawSeconds (0 .. 0.4, default 0 in the public build). The number of draws, the items and the box are the game's. The plugin's
//      own waits go too: the jackpot movie is skipped as soon as the game takes the skip key (1.0.0 waited 0.2 s; in the
//      first 0.3 s of the movie a frame or frame count that is not ready yet means "try again", not "give up"), and a
//      restart writes the shorter of cs+0x464 and cs+0x468 (0.1 s, the wait the game itself uses before a round it starts
//      on its own) into cs+0x46C.
//   3. FastResult: in the result (state 10) after a round this plugin pressed, each of the three lane animations
//      (cs+0x518 + k * 0x58, 0.1 s, started by the payout) whose time +0x2C is below its length +0x30 gets time = length.
//      Its own update then sets the end value and passes it to the GUI as every frame; the length is never written.
//   4. FastEvents: in state 4, while the game waits for an event (cs+0x778, phase cs+0x77C == 1) after a round this
//      plugin pressed: for the bonus-time changes (events 1, 2, 5, 6) the game waits until the hunter's action
//      calls a function that does nothing but write cs+0x78C = 1; the plugin writes that byte itself instead of calling
//      it. For events 3 and 4 (a 3 s timer cs+0x788) the timer is set to 0. The hunter's action itself goes on.
// The GUI event queue: the payout and the jackpot draws add their events to the queue of sMhGUI ([sMhGUI] + 0x4F60, 128
// entries of 0x80 bytes, count qword [sMhGUI] + 0x8F60), and the game does not check its size; the GUI update handles
// the events and sets the count to 0. Before every key write and before the FastResult and FastJackpot writes, the plugin
// reads the count and waits (writes nothing) while it is above 32. This check is required by FastWaits, FastJackpot's two
// game waits and FastResult: when its start check fails they are not used.
// The reward pop-ups (1.1.1). The Steamworks screen (uGUISteam; the object [cs+0x7D0]; found as the game finds it for its
// events: the first object of sMhGUI's GUI list, [sMhGUI] + 0x278 with the dword count [sMhGUI] + 0x268, that has the
// uGUISteam vtable) shows every reward as a pop-up: 19 pop-ups (screen + 0x2B08, 0xD8 bytes each), each shown for 10 s
// (ranks 0..3) or 5 s (ranks 4..6). Each payout and each jackpot draw adds one entry to the list of rewards waiting for a
// free pop-up (screen + 0x3B10, 19 entries of 0x18 bytes, count qword screen + 0x3CD8); the screen's update takes at most
// one entry per frame, and only while a pop-up is free. The game does not check the size of that list: a 20th entry is
// written over the screen's fields after it, the 41st over the vtable of the status panel (cGUISteamStatus, screen +
// 0x3EE0) and the 42nd over its parts +0x10 / +0x18. The next start of a run (the start key, the game's own 4 -> 6 or
// AutoRestart: the start event, whose handler hides that panel through those parts) then crashes the game. The game's own
// pace (about one reward a second) does not fill the list; 1.1.0's fast mode (about 16 rewards a second, and 18 jackpot
// draws in 1 s) did. 1.1.1 reads the count every frame in the states 4..12:
//   - the key that ends a round (the third) is written only while at most RewardPopupLimit (0 .. 8, default 1) rewards
//     wait for a pop-up;
//   - with FastWaits or FastJackpot in use, the jackpot's next draw waits too: while more than RewardPopupLimit rewards
//     wait, the wait to the next draw (cs+0x494) is kept at the game's own 0.4 s (written back each frame, so the game
//     does not draw), and FastDrawSeconds is used only while at most that many wait. A hold longer than 30 s stops the
//     plugin;
//   - it stops, and does not restart, when more than 12 rewards wait, when the count is not 0..19, or when the status
//     panel's vtable, its owner or its parts +0x10 / +0x18 / +0x20 are not what the game writes there (the parts +0x18 /
//     +0x20: 0, or an object whose vtable is in the game's image). A screen object once found so is not used again (the
//     plugin stops again whenever it is switched on while that object is the screen). A restart also needs the screen
//     found and its status panel set up.
// FastWaits needs this check and FastJackpot's check of the draw wait (the draws are held through the same wait); when
// either start check fails FastWaits is not used, and without this check FastDrawSeconds is not used either.
// 1.1.2, three more settings (FastPopups and FastTalk on by default, EvenRounds off; each with its own start check; the
// safeguards of 1.1.1 stay as they are):
//   - FastPopups: the 19 pop-ups take only about 1.9 rewards a second, so with FastWaits the rounds came in bursts with
//     pauses of about 3 s. With FastWaits or FastJackpot in use, the time a NEW pop-up is shown (each pop-up's +0x8 for
//     ranks 0..3 and +0xC for ranks 4..6, which the screen's constructor sets to 10 s and 5 s and the screen reads only when
//     it places a pop-up) is set to PopupSeconds and half of it, once per screen object and only when all 19 pop-ups are as
//     the constructor builds them (vtable, slide, 10 s / 5 s, state 0..4; anything else: another mod, not used). They are
//     checked 4 times a second and set back to 10 s / 5 s when the plugin turns off (key, menu, any stop), leaves the states
//     4..12 or the Steamworks, when FastPopups is not in use, when a value is found changed, when a pop-up keeps fading for
//     FadeStuckSeconds (the part is then not used again in the session) and when the plugin is unloaded; only the values
//     that still hold what was written, only on pop-ups with the pop-up vtable, and only while the screen object is in
//     sMhGUI's GUI list with the uGUISteam vtable (otherwise nothing is written and it is tried again; a new screen object
//     makes the plugin forget the old one without touching it). Pop-ups shown already keep their time. Not save data.
//   - FastTalk: when a bonus time starts (the bonus-time changes 1 and 5) the game asks the hunter for facility action
//     0x29, whose camera shows the machine for about 2.5 s (the old man's line comes with it). While that camera plays, the
//     GUI base shuts the input of every GUI that does not skip the scene checks, the Steamworks screen included, and real
//     keys do not count. With FastTalk the key is written all the same, but only within TalkWindowSeconds of seeing that
//     change in state 4 and only while the hunter's camera is the ONLY reason the screen takes no input, read as the game
//     decides it (the camera check, the other scene checks, the flags with sMhGUI, the hide masks, the stage, the jackpot
//     movie, the screen's own gate bit, the focus level and the screen open). The key step of state 8 reads cs+0x483 next to
//     the real key, without the GUI gate. Nothing else is written; the hunter's action goes on. The key that ends a round
//     (the third) is written during the camera only when that round cannot reach a jackpot (the forecast of the item log
//     check, worked out when the round began, is false); otherwise it waits for the camera to end, as 1.1.1 did. The
//     game itself never starts a jackpot while that camera plays (the camera shuts the real keys, and a round that rolls
//     a bonus time cannot be a jackpot round), and the jackpot's movie start, its end (which resets the hunter's camera
//     and asks for a facility action) and the bonus-time end of the jackpot round are kept out of it this way.
//   - EvenRounds: with FastWaits in use, the key that ends a round at most once every (the time a new pop-up is shown +
//     0.15 s) / 19, two in a row after a pause (reads only). With FastPopups and the default PopupSeconds this is
//     shorter than a round; with a larger PopupSeconds (above about 1.3 s at 120 frames a second) it is not.
// The log (WriteLog) has a line for every part applied, set back or not used, and the time between rounds.
//
// The minigame as this plugin uses it (cs = cSteamControl = [sFacility] + 0x348, build 421810):
//   state 6 starts a round: takes the fuel (natural first, then stored; not in modes 1..3) and writes what it took to
//     cs+0x478 / cs+0x47C; makes the answer cs+0x8..0xA (step -> key index 0/1/2); clears the step cs+0x44F, the hits,
//     the misses, the pressed-key mask cs+0x10 and the cue cs+0x14. Then state 7 (waits on cs+0x46C), then state 8.
//   state 8 (the keys): returns while cs+0x46C > 0, cs+0x470 > 0 or cs+0x48D == 1 (a dialog is open); then the cancel
//     button (at the first key the fuel of the round is given back, and state 5); then for key 0, 1, 2 in this order: a
//     key whose bit in cs+0x10 is clear counts as pressed when the real key is down, OR cs+0x483 == that key, OR the "any
//     button" input. cs+0x483 is set back to 0xFF on every such pass; what follows is the same for all three ways. A
//     real key counts only while the input gate of the Steamworks GUI [cs+0x7D0] is open (bit 10 of [gui+0x229C] clear
//     and [gui+0x22C2] or [gui+0x22C1] set); this plugin writes only while it is open (FastTalk: or while only the
//     hunter's camera after a bonus-time change shuts it).
//   state 10 (the result) writes cs+0x483 itself (0xFF, then a real key pressed during the result). At its end: state 11
//     (then 12 = jackpot, then 4) when a jackpot is pending (cs+0x4A0 == 1), state 11 (then 4) when a bonus type was
//     rolled (cs+0x488) or an event is showing (cs+0x778), else state 6 when there is enough fuel or in modes 1..3, else 4.
//   state 4: with no event (cs+0x778 == 0) it resets and goes to 5 (the run of rounds ended). With an event it waits
//     until cs+0x77C == 2, then goes on to 6 by itself when there is enough fuel or in modes 1..3, else to 5.
//   state 5 waits for the start key. After a jackpot the event has ended long before state 4, so the game goes
//     12 -> 4 -> 5: this is where this plugin restarts (AutoRestart). With FastJackpot the jackpot is shorter than the 3 s
//     of its event, so the game itself goes 12 -> 4 -> 6 when the event ends (FastEvents: at once) and there is fuel.
//   The item log cs+0x18 + i*0x18 (44 entries, count qword cs+0x438) gets one entry for every new item id given by the
//     payout or the jackpot. The game does not check its size: the 45th distinct id would be written over cs+0x440..0x44F
//     (cs+0x440 the gauge-gain row; the state; the next state; the miss flag; the hits; the misses; the step); the count
//     itself is only incremented. It is cleared only when a Steamworks session starts. This plugin stops before a round
//     or a restart that could reach 45.
//   The jackpot (in the payout): the gain is the byte [row + 8 + idx] of the gain table (row cs+0x440, or 0 in mode 3;
//     idx 2 + (cs+0x4A9 != 0) for a round with 3 hits), doubled in mode 3 and halved in mode 2; it is added to the gauge
//     slot+0x102FE4, which is capped at the threshold (500 when slot+0x48 bit 4 is clear, else 1000 when bit 5 is set,
//     else 750). The jackpot is set (cs+0x4A0 = 1) only when the round had no miss (a round without a miss has 3 hits)
//     and gauge + gain >= threshold. It sets the gauge to 0 and draws its 2 x mult + 8 items from ONE reward table,
//     picked by the season index.
//
// The key write: cs+0x483 = k with k = answer[step], with WriteProcessMemory on its own process, on the game thread
// (OnUpdate), at most once per frame, and read back. It writes only when, in the same frame:
//   - the plugin is on, the start checks passed (build 421810, the bytes of every game site as expected);
//   - [sFacility] is a readable pointer, the vtable at cs is cSteamControl's, state cs+0x444 == 8;
//   - cs+0x46C <= 0, cs+0x470 <= 0, cs+0x48D != 1, cs+0x483 == 0xFF (nothing buffered), step 0..2, k = answer[step] in 0..2,
//     bit k of cs+0x10 clear, the three answer bytes are 0, 1, 2 in some order, the GUI input gate is open (FastTalk: or
//     shut only by the hunter's camera, see 1.1.2);
//   - the round was started with nothing pressed and every key pressed in it so far was pressed by this plugin (a key
//     pressed by hand leaves the round to the player); the last write was taken by the game (cs+0x483 back to 0xFF);
//   - SoloOnly (off by default): no other hunter in sPlayer's 24 slots and at most 1 member in the quest network session (checked at the
//     first key of a round, before every key write, before the jackpot movie skip, before a restart and before every
//     fast mode write: FastWaits writes only while solo, checked every 0.5 s, and sets its waits back when not solo; the
//     other fast parts stop the plugin, as the movie skip does);
//   - the GUI event queue holds at most 32 events;
//   - the item log check: entries + (1 if the reward lane's id is new) + (new jackpot ids) <= 44. The new jackpot ids are 0
//     when the round cannot reach a jackpot (gauge + gain < threshold, worked out as the payout does), else the rank 4..6
//     ids of the reward table the jackpot draws from that are not in the log yet, at most 2 x mult + 8. When the gauge,
//     the gain or the table cannot be read, the jackpot ids are counted (all six tables when the table is not known).
// Nothing is written and nothing is called when any read fails.
//
// It turns itself off (Enabled = false in memory) until switched on again, and logs why:
//   - after a round has been seen since it was switched on: sFacility is 0, the state is 0..3 or 13..14 (leaving), or the
//     state is 5 (the run of rounds ended) and AutoRestart does not apply (not after a jackpot of a round this plugin
//     pressed, AutoRestart off, out of fuel, gauge not 0, not solo, the item log check, or the restart not taken
//     within 1 s);
//   - when the player is not solo (SoloOnly: at the first key, before a key write, before the jackpot movie skip,
//     before a restart, before a FastResult, FastJackpot or FastEvents write), when the item log check fails, when a read
//     fails during a run, when a write fails or is not taken in 10 s.
// Like pressing by hand, it uses whatever fuel the game takes for a round: natural fuel first, then stored fuel.
// Switching: ToggleKey (Ctrl+End; only while the game window is in front). The optional menu mod (ModMenu) switches the
// public bool Enabled of the private field _config through the private SetEnabled(bool, string) and reads the private
// bool _ready, all by reflection: keep these names. Switching never writes SteamAutoPress.json. There is no chat line; a
// small ImGui text is drawn (ShowStatus, in the language of `Language`) from a string the game thread prepared; the
// render thread reads no game memory.
// Own log (WriteLog, off by default): nativePC\plugins\CSharp\SteamAutoPress\logs\SteamAutoPress_<date>.log.
using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Numerics;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using ImGuiNET;
using SharpPluginLoader.Core;
using SharpPluginLoader.Core.Configuration;
using SharpPluginLoader.Core.Entities;
using SharpPluginLoader.Core.Memory;

namespace SteamAutoPress
{
    public class Config : IConfig
    {
        public string Name { get; set; } = "SteamAutoPress";
        public string Version { get; set; } = "1";
        // Automatic pressing. false at every start unless set to true here; ToggleKey and the optional menu mod switch it in memory only.
        public bool Enabled { get; set; } = false;
        // "Ctrl+End" by default. A key name (End, Home, Insert, Delete, PageUp, PageDown, Pause, ScrollLock, PrintScreen,
        // Apps, F1-F12, NumPad0-9, a letter or digit), optionally with Ctrl+ / Shift+ / Alt+ in front. "" = no key.
        public string ToggleKey { get; set; } = "Ctrl+End";
        // true = only when no other hunter is in the stage and the quest session has at most 1 member (the keys, the jackpot
        // movie skip, the restart and every fast mode write). false (the default) = no such check.
        public bool SoloOnly { get; set; } = false;
        // Skip the jackpot movie the way the skip key does, after a round this plugin pressed.
        public bool SkipResults { get; set; } = true;
        // After a jackpot ended the run of rounds, start the next run the way the start key does.
        public bool AutoRestart { get; set; } = true;
        // Own log file in the logs folder next to the DLL. false = no log file or folder is created.
        public bool WriteLog { get; set; } = false;
        // A small text on the screen while it is on, and for a few seconds after it turned off.
        public bool ShowStatus { get; set; } = true;
        // Language of the on-screen text: "en" (English) or "ja" (Japanese).
        public string Language { get; set; } = "en";

        // ---- fast mode (1.1.0); all on by default; each part is used only while the plugin is on ----
        // The game's own waits before and after each key (0.25 / 0.35 / 0.35 / 0.40 / 0.50 / 0.10 s) are each set to the
        // shorter of FastWaitSeconds and that value while the plugin is on, and set back when it turns off or leaves the
        // Steamworks. Rounds pressed by hand are faster too while they are short.
        public bool FastWaits { get; set; } = true;
        // 0 .. 0.25 (seconds); values outside are clamped, anything not a number gives 0. A wait the game makes shorter
        // (the 0.1 s after the result) is never made longer: it stays at the game's value.
        public float FastWaitSeconds { get => _fastWaitSeconds; set => _fastWaitSeconds = Clamp(value, 0f, 0.25f, 0f); }
        // After a round this plugin pressed: no 1 s wait before a jackpot or a bonus-time change, FastDrawSeconds between the
        // jackpot draws instead of 0.4 s, the jackpot movie skipped at once, and a restart with the short wait.
        public bool FastJackpot { get; set; } = true;
        // 0 .. 0.4 (seconds); 0 (default) = one draw per frame. Values outside are clamped, anything not a number gives 0.05.
        public float FastDrawSeconds { get => _fastDrawSeconds; set => _fastDrawSeconds = Clamp(value, 0f, 0.4f, 0.05f); }
        // After a round this plugin pressed: the game does not wait for the hunter's action at a bonus-time change, nor for
        // the 3 s of an event with a timer.
        public bool FastEvents { get; set; } = true;
        // After a round this plugin pressed: the three button animations of the result (0.1 s) end at once.
        public bool FastResult { get; set; } = true;

        // ---- 1.1.1 ----
        // The Steamworks screen shows each reward as a pop-up (19 at once, each for 10 s or 5 s); rewards that come faster
        // wait in a list of 19 that the game does not check. The key that ends a round is written only while at most this
        // many rewards wait, and, with FastWaits or FastJackpot, the jackpot's next draw waits too. 0 .. 8 (values outside
        // are clamped). Larger values only let more rewards wait; they do not make the rounds faster.
        public int RewardPopupLimit { get => _rewardPopupLimit; set => _rewardPopupLimit = value < 0 ? 0 : value > 8 ? 8 : value; }

        // ---- 1.1.2; FastPopups and FastTalk on by default, EvenRounds off ----
        // The screen shows each reward as a pop-up for 10 s (ranks 0..3) or 5 s (ranks 4..6), 19 at a time: about 1.9 rewards
        // a second, so with FastWaits the rounds come in bursts with pauses of about 3 s. true = while the plugin is on and
        // FastWaits or FastJackpot is in use, a new pop-up is shown for PopupSeconds (ranks 0..3) or half of it (ranks 4..6);
        // the game's 10 s / 5 s are set back when the plugin turns off, leaves the Steamworks or is unloaded. The pop-ups
        // flash by. RewardPopupLimit and the stops of 1.1.1 stay.
        public bool FastPopups { get; set; } = true;
        // 0.25 .. 10 (seconds); values outside are clamped, anything not a number gives 0.5.
        public float PopupSeconds { get => _popupSeconds; set => _popupSeconds = Clamp(value, 0.25f, 10f, 0.5f); }
        // When a bonus time starts, the game shows the machine with a short camera (about 2.5 s; the old man's line comes with
        // it) and the Steamworks screen takes no real key meanwhile. true = the keys are written all the same while that
        // camera is the only reason (the game's key step takes the plugin's key without that check). The key that ends a
        // round that could reach a jackpot still waits for the camera to end, so a jackpot never starts during it.
        public bool FastTalk { get; set; } = true;
        // With FastWaits in use: the key that ends a round at most once every (the time a new pop-up is shown + 0.15 s) / 19
        // (about 0.53 s with the game's 10 s), two in a row after a pause: even rounds instead of bursts and pauses, at about
        // the same speed. With FastPopups and the default PopupSeconds this spacing is shorter than a round and changes
        // nothing; with a larger PopupSeconds it spaces the rounds out too.
        public bool EvenRounds { get; set; } = false;

        // ---- 1.2.0 ----
        // With the game's "x10 fuel" choice: the multiplier used instead of 10 while the plugin is on (fuel per round
        // 10 x this, items x this, jackpot 2 x this + 8 draws). 1 .. 1000; 10 = the game as it is. Values outside are clamped.
        public int FuelMultiplier { get => _fuelMultiplier; set => _fuelMultiplier = value < 1 ? 1 : value > 1000 ? 1000 : value; }

        // ---- 1.2.1 (on by default) ----
        // 1.2.1: true = while the plugin is on and the fuel multiplier table holds a value above 10 written by this plugin,
        // the jackpot's rank-6 draws (King Armor Sphere x1, about FuelMultiplier of them, only with the game's x10 fuel
        // choice selected) show no pop-up and play no sound.
        // The items are given before the pop-up is queued (the game's +0x6661B0), so nothing is lost; the jackpot then takes
        // about one frame a draw (with FastJackpot and FastDrawSeconds 0) instead of waiting for free pop-ups.
        public bool QuietRankSixDraws { get; set; } = true;

        private float _fastWaitSeconds = 0f, _fastDrawSeconds = 0f, _popupSeconds = 0.5f;
        private int _rewardPopupLimit = 1, _fuelMultiplier = 10;
        private static float Clamp(float v, float lo, float hi, float bad) => !float.IsFinite(v) ? bad : v <= lo ? lo : v >= hi ? hi : v;
    }

    public unsafe class Plugin : IPlugin
    {
        public string Name => "SteamAutoPress";
        public string Author => "LoneWolfYamamoto";
        private const string Ver = "1.2.1";
        private const uint Build421810 = 0x66D13CB6;

        // ---------- game addresses (RVA, build 421810) ----------
        private const long RvaFacility = 0x4F87C30, RvaUserData = 0x5013950, RvaPlayerMgr = 0x500ECA0, RvaNet = 0x51C46B8;
        private const long RvaSteamVtbl = 0x2FCD4E0, RvaFuelTable = 0x3E96978, RvaGetSlot = 0x1B8DBB0, RvaCost = 0x5C9900;
        private const long RvaJumpTable = 0x6680D4, RvaState4 = 0x666EFD, RvaState5 = 0x666FA4, RvaState8 = 0x667416, RvaState12 = 0x667DEB;
        // restart (the start code of state 5, the sound event name, the two functions it calls, the fuel check)
        private const long RvaStartSite = 0x667245, RvaStartName = 0x2FCD508, RvaSound = 0x665090, RvaStartFn = 0x6688B0, RvaHasFuel = 0x5C9FF0;
        // jackpot movie (the stage object, its movie and the movie update, the fade-out, the GUI flag and the skip key)
        private const long RvaJackpot = 0x668110, RvaStage = 0x500DE70, RvaStageVtbl = 0x33F4930, RvaStageMove = 0x1A84140, RvaMovieUpdate = 0x1A89900;
        private const long RvaMovieRunning = 0x1A83BA0, RvaMovieStart = 0x1A86AB0, RvaMovieVtbl = 0x349AAC8, RvaFrames = 0x221E3B0;
        private const long RvaFadeOwner = 0x500DED0, RvaFadeOwnerVtbl = 0x33F4F70, RvaFadeOut = 0xFCC500, RvaFadeSeconds = 0x33F4F50;
        private const long RvaMhGui = 0x51C4640, RvaSkipKey = 0x18BCDC0;
        // reward tables (6 season tables, as DrawLane reads them) and the jackpot draw count
        private const long RvaTables = 0x5012AF0, RvaJackpotMult = 0x5C99B0;
        // the jackpot forecast of the item log check: the payout's gain and jackpot check, the threshold, the gain, its table,
        // AddGauge, the table row lookup
        private const long RvaPayoutGain = 0x6659A6, RvaThreshold = 0x5C96E0, RvaGain = 0x5C9390, RvaGainTable = 0x5012B30, RvaAddGauge = 0x1349790,
                           RvaTableRow = 0x462700;
        // the reward table the jackpot draws from: DrawLane, the function that picks its table, the season index
        private const long RvaDrawLane = 0x5C99E0, RvaActiveTable = 0x5C9C00, RvaSeason = 0x18AC680, RvaSeasonBody = 0x18AC5E0, RvaLogAdd = 0x6661B0;
        // fast mode: the states 10 and 11, the jackpot draw wait, the lane animations (their object, vtable, done check,
        // start and update), the event phases, the function that ends an event, and sMain (its frame time counts the waits down)
        private const long RvaState10 = 0x667B9C, RvaState11 = 0x667DA4, RvaDrawWait = 0x6681B0;
        private const long RvaLaneVtbl = 0x2FB2740, RvaLaneNew = 0x586B50, RvaLaneDone = 0x586E30, RvaLaneStep = 0x586E60, RvaLaneUpdate = 0x587060,
                           RvaLaneStart = 0x5873F0, RvaAnimStart = 0x587230, RvaLaneRestart = 0x586D90;
        private const long RvaEventTail = 0x667FC3, RvaEventDone = 0x668700, RvaMain = 0x51C4148;
        // the GUI event queue of sMhGUI: the function that adds an event (no size check), its 128 entries and the count
        private const long RvaGuiPush = 0x509DC0;
        private const int OffGuiQueue = 0x4F60, OffGuiQueueCount = 0x8F60, GuiQueueSize = 128, GuiQueueLimit = 32;
        // 1.1.1, the reward pop-ups: the Steamworks screen (uGUISteam): its vtable, its open and update (vtable slots 74 and
        // 76), the add to its list of waiting rewards (no size check), its pop-up update, the clear of that list, its start
        // handler; the status panel (cGUISteamStatus): vtable, constructor, hide, setup; the lookup of a GUI in sMhGUI's GUI
        // list; the GUI events of a reward and of the start (std::function vtables and their calls)
        private const long RvaGuiSteamVtbl = 0x30AD808, RvaScreenOpen = 0xAD38B0, RvaScreenUpdate = 0xAD40B0, RvaPopupAdd = 0xAD33B0,
                           RvaPopupUpdate = 0xAD43B0, RvaPopupClear = 0xAD3F70, RvaStartHandler = 0xAD5000;
        private const long RvaStatusVtbl = 0x2FB1FB8, RvaStatusCtor = 0x57C130, RvaStatusHide = 0x57C4D0, RvaStatusSetup = 0x57C5D0;
        private const long RvaGuiFind = 0x663F70, RvaRewardEvent = 0x2FCDA10, RvaRewardCall = 0x664D90, RvaStartEvent = 0x2FCD8C0, RvaStartCall = 0x664DF0;
        // sMhGUI's GUI list; the screen's 19 pop-ups, its list of waiting rewards (19 entries) and their count, the status
        // panel; above PopupStopAt waiting rewards the plugin stops (its own pace keeps them at RewardPopupLimit + 2 at most)
        private const int OffGuiListCount = 0x268, OffGuiList = 0x278;
        private const int OffPopups = 0x2B08, PopupSize = 0xD8, PopupCount = 19, OffPendingList = 0x3B10, OffPendingCount = 0x3CD8,
                          OffStatus = 0x3EE0, PopupStopAt = 12;
        private const double HoldMaxSeconds = 30.0;
        private const uint DrawWaitBits = 0x3ECCCCCD;   // the game's 0.4 s between two jackpot draws
        // 1.1.2, FastPopups: each of the 19 pop-ups (screen + 0x2B08 + i * 0xD8): its vtable +0x0, the time a new pop-up is
        // shown +0x8 (ranks 0..3) and +0xC (ranks 4..6), read only when the screen places a pop-up; its slide (vtable +0x10,
        // ease +0x18); its state +0x48 (0 free, 1 new, 2 shown, 3 fading, 4 done; the fade's end event sets 4)
        private const long RvaPopupVtbl = 0x30AD7E0, RvaTweenVtbl = 0x2F10440, RvaTweenEase = 0x2174C70, RvaFadeEndVtbl = 0x30ADE30, RvaFadeEndCall = 0xAD32C0;
        private const int OffShow = 0x8, OffShowHigh = 0xC, OffTween = 0x10, OffEase = 0x18, OffPopState = 0x48;
        private const uint ShowBits = 0x41200000, ShowHighBits = 0x40A00000;   // the constructor's 10.0 s and 5.0 s
        private const double FadeStuckSeconds = 5.0;   // the fade's own length is not known; it is expected to be far shorter
        // 1.1.2, FastTalk: the NPC manager, the object whose +0xD2EE the GUI flag 0x800 checks, the master hunter, the camera
        // check (hunter, controller), the GUI suppression, the GUI base update (the screen's vtable slot 9), the focus check
        // of a GUI, the GUI hide masks, the NPC check
        private const long RvaNpcMgr = 0x500EBB0, RvaGameState = 0x51C42B8, RvaMasterHunter = 0x1B42010, RvaCamBusy = 0x1AC4120, RvaCamBusyCtl = 0x1198430,
                           RvaSuppress = 0x1FB4D10, RvaGuiBaseUpdate = 0x1FB6A70, RvaGuiAccepts = 0x1FB60B0, RvaHideMask = 0x1ADF9D0, RvaNpcBusy = 0x1B26900,
                           RvaPlayerRequest = 0x1B463F0;
        // the hunter's camera controller [hunter + 0x12608]: the camera +0x1390, its time left +0x13B8 and blend back +0x13C0;
        // the camera's "playing" byte +0x1E9. A GUI: its priority +0x1CC0, state +0x1D04 (2: open), hide mask +0x1D60 (two
        // dwords), accept list +0x20B8 (dwords, qword count +0x20D8), flags +0x2298 / +0x229C, input bytes +0x22C1 / +0x22C2.
        // sMhGUI: the focus level +0x147AC, the hide mask +0x15068.
        private const int OffHunterCam = 0x12608, OffCamObj = 0x1390, OffCamLeft = 0x13B8, OffCamBack = 0x13C0, OffCamPlaying = 0x1E9;
        private const int OffGuiPrio = 0x1CC0, OffGuiState = 0x1D04, OffGuiHideMask = 0x1D60, OffGuiAccept = 0x20B8, OffGuiAcceptCount = 0x20D8,
                          OffGuiFlags = 0x2298, OffGuiFlags2 = 0x229C, OffMhGuiFocus = 0x147AC, OffMhGuiHideMask = 0x15068;
        private const double TalkWindowSeconds = 6.0;   // the camera ends about 2.5 s after the bonus-time change
        private const long CsOffset = 0x348, SlotSize = 0x26CC00;
        // cSteamControl fields
        private const int OffAnswer = 0x8, OffPressed = 0xB, OffMask = 0x10, OffLog = 0x18, OffLogCount = 0x438, OffState = 0x444,
                          OffMiss = 0x44C, OffHits = 0x44D, OffMisses = 0x44E, OffStep = 0x44F, OffStartLock = 0x464, OffLock = 0x46C,
                          OffChatter = 0x470, OffTakenNatural = 0x478, OffTakenStored = 0x47C, OffBuffer = 0x483, OffBoxFull = 0x48C,
                          OffDialog = 0x48D, OffJpStep = 0x490, OffJpLeft = 0x498, OffScore = 0x49C, OffJackpot = 0x4A0, OffLucky = 0x4A8,
                          OffBonus = 0x4A9, OffLanes = 0x4B8, OffNextState = 0x448, OffBonusType = 0x488, OffEvent = 0x778,
                          OffEventPhase = 0x77C, OffQueued = 0x7A0, OffGuiObj = 0x7D0, OffGainRow = 0x440;
        // fast mode fields: the six waits (0x454 .. 0x468), the phase timer of states 9..11, the jackpot draw wait, the three
        // lane animations (0x58 bytes each: vtable, time +0x2C, length +0x30), the event timer and the event's done byte
        private const int OffWaits = 0x454, OffPhaseTimer = 0x474, OffDrawWait = 0x494, OffLaneAnims = 0x518, LaneSize = 0x58,
                          OffEventTimer = 0x788, OffEventDone = 0x78C, OffResultWait = 0x468;
        private const int LogSlots = 44;
        // cs+0x000 .. cs+0x7A7 is read every frame (the four lanes end at +0x517; the lane animations at +0x518 .. +0x61F and
        // the event fields are used by the fast mode and the log).
        // The game itself uses cSteamControl up to cs+0x7E7; the GUI object pointer cs+0x7D0 is read separately.
        private const int BlockSize = 0x7A8;
        // save slot fields
        private const int OffNatural = 0x102FDC, OffStored = 0x102FE0, OffGauge = 0x102FE4, OffBonusTime = 0x102FE6,
                          OffMode = 0x102FEC, OffMult = 0x26A548, OffGaugeFlags = 0x48;

        // every site the plugin relies on; "??" = any byte (relative addresses, checked separately where they matter)
        private static readonly (string name, long rva, string pat)[] Sites =
        {
            ("update: state read", 0x666CBA, "8B 81 44 04 00 00 33 FF"),
            ("StartRound head", 0x666640, "48 89 5C 24 18 56 57 41 57 48 81 EC E0 00 00 00 BE 03 00 00 00 48 89 AC 24 00 01 00 00 8B EE 48 8D B9 18 07 00 00"),
            ("StartRound fuel", 0x6666DE, "48 8B 0D ?? ?? ?? ?? E8 ?? ?? ?? ?? 45 33 FF 8B 88 EC 2F 10 00 FF C9 83 F9 02 0F 86 87 00 00 00 48 8B 0D ?? ?? ?? ?? E8 ?? ?? ?? ?? 44 8B B0 DC 2F 10 00 E8"),
            ("StartRound fuel taken, natural only", 0x666737, "89 AB 78 04 00 00 44 89 BB 7C 04 00 00"),
            ("StartRound fuel taken, with stored", 0x666778, "44 89 B3 78 04 00 00 89 AB 7C 04 00 00"),
            ("StartRound answer", 0x666785, "33 C0 48 8D 0D ?? ?? ?? ?? 66 89 43 08 88 43 0A E8 ?? ?? ?? ?? 8B F8 48 8D 0D ?? ?? ?? ?? B8 AB AA AA AA F7 E7 D1 EA 8D 14 52 2B FA C6 44 1F 08"),
            ("StartRound clears the mask", 0x6669D2, "4C 89 7B 10"),
            ("state 8 gates", 0x667416, "0F 2F C7 0F 87 ?? ?? ?? ?? 0F 2F CF 0F 87 ?? ?? ?? ?? 40 38 B3 8D 04 00 00 0F 84"),
            ("state 8 input object", 0x667435, "48 8B 8B D0 07 00 00 45 33 C0 8B D6"),
            ("state 8 key 0", 0x6676D9, "40 38 BB 83 04 00 00 74 05 45 84 F6 74 09 45 32 FF 83 4B 10 01"),
            ("state 8 key 1", 0x667707, "80 BB 83 04 00 00 01 74 05 45 84 F6 74 09 83 4B 10 02 41 B7 01"),
            ("state 8 key 2", 0x667736, "80 BB 83 04 00 00 02 74 05 45 84 F6 74 07 83 4B 10 04 41 B7 02"),
            ("state 8 buffer reset", 0x66774B, "C6 83 83 04 00 00 FF"),
            ("press check", 0x667777, "44 38 7C 18 08 74 09 80 BB A8 04 00 00 01 75 03"),
            ("GUI input gate, keyboard and mouse", 0x1FB62D0, "40 53 48 83 EC 20 8B DA 4D 85 C0 74 0A 41 80 B8 72 01 00 00 00 74 0D 8B 81 9C 22 00 00 C1 E8 0A A8 01 75 3C 80 B9 C2 22 00 00 00 75 09 80 B9 C1 22 00 00 00 74 2A"),
            ("GUI input gate, pad", 0x1FB6760, "4D 85 C0 74 0A 41 80 B8 72 01 00 00 00 74 0D 8B 81 9C 22 00 00 C1 E8 0A A8 01 75 21 80 B9 C2 22 00 00 00 75 09 80 B9 C1 22 00 00 00 74 0F"),
            ("reward pick", 0x665FED, "80 B9 4C 04 00 00 00 48 8B F9 0F 85 76 01 00 00 80 B9 A9 04 00 00 01 0F 85 54 01 00 00"),
            ("reward lanes", 0x666152, "B8 B8 04 00 00 BB 03 00 00 00 EB 31 80 B9 4D 04 00 00 03 75 15 BB 02 00 00 00 B8 D0 04 00 00"),
            ("item log search", 0x66624F, "4C 8B 86 38 04 00 00 33 D2 41 B6 01 4D 85 C0 74 44 44 8B 4F 08 33 C9 66 66 0F 1F 84 00 00 00 00 00 48 8D 04 49 44 3B 4C C6 20 74 0B FF C2 8B CA 49 3B C8 72 EC"),
            ("item log add", 0x6662E1, "48 FF 86 38 04 00 00 48 8B 86 38 04 00 00 8B 54 24 28 8B 5C 24 2C 48 8D 0C 40 48 8D 3C CE"),
            ("session start clears the item log", 0x66905C, "4D 89 BE 38 04 00 00"),
            ("GetCurrentSlot", RvaGetSlot, "48 63 81 A0 00 00 00 48 69 C0 00 CC 26 00 48 03 81 A8 00 00 00 C3"),
            ("sFacility store", 0xF9826D, "48 89 35 ?? ?? ?? ??"),
            ("sFacility + 0x348", 0xF981CA, "48 8D 8E 48 03 00 00"),
        };
        private const string CostPat = "48 83 EC 28 48 8B 0D ?? ?? ?? ?? E8 ?? ?? ?? ?? 0F B6 88 48 A5 26 00 33 C0 80 F9 02 0F 42 C1 48 8D 0D ?? ?? ?? ?? 8B 04 81 8D 04 80 03 C0 48 83 C4 28 C3";

        // AutoRestart: the state 4 end of a run, the state 5 code up to the start, the two functions it calls, the fuel check
        private static readonly (string name, long rva, string pat)[] RestartSites =
        {
            ("state 4", RvaState4, "39 BB 78 07 00 00 75 24 48 8B CB E8 C3 F5 FF FF 8B 83 58 04 00 00 BE 05 00 00 00 89 83 6C 04 00 00 89 B3 44 04 00 00"),
            ("state 5 gates and cancel", RvaState5, "0F 2F C7 0F 87 CC 0C 00 00 0F 2F CF 0F 87 C3 0C 00 00 40 38 B3 8D 04 00 00 0F 84 B6 0C 00 00 48 8B 8B D0 07 00 00 45 33 C0 8B D6 E8 CC F8 94 01 84 C0"),
            ("state 5 fuel, start key and start", 0x6671ED,
                "E8 FE 2D F6 FF 84 C0 75 1D 48 8B 0D 53 C7 9A 04 E8 AE 69 52 01 8B 88 EC 2F 10 00 FF C9 83 F9 02 0F 87 66 0A 00 00 " +
                "48 8B 8B D0 07 00 00 45 33 C0 41 8D 50 05 E8 3A F5 94 01 84 C0 75 1B 48 8B 8B D0 07 00 00 45 33 C0 41 8D 50 59 E8 93 F0 94 01 84 C0 0F 84 34 0A 00 00 " +
                "48 8D 15 BC 62 96 02 48 8B CB E8 3C DE FF FF 48 8B CB E8 54 16 00 00 8B 83 64 04 00 00 89 83 6C 04 00 00 C7 83 44 04 00 00 06 00 00 00"),
            ("start sound event", RvaSound, "48 89 5C 24 08 48 89 74 24 10 57 48 81 EC E0 00 00 00 48 8B 1D 97 F5 B5 04 48 8B FA 48 8B F1 80 7B 30 00 75 09 80 3D 4C F0 B5 04 00 74 0A 48 8D 4B 08 FF 15 38 DF 7A 02"),
            ("start event", RvaStartFn, "48 89 5C 24 08 57 48 81 EC E0 00 00 00 48 8B F9 33 C9 E8 89 19 F6 FF 48 8B 1D 72 BD B5 04 80 7B 30 00 75 09 80 3D 2D B8 B5 04 00 74 0A 48 8D 4B 08 FF 15 19 A7 7A 02"),
            ("fuel check", RvaHasFuel, "48 89 5C 24 08 57 48 83 EC 20 48 8B 0D 4F 99 A4 04 E8 AA 3B 5C 01 0F B6 88 48 A5 26 00 33 C0 80 F9 02 0F 42 C1 48 8D 0D 5C C9 8C 03 8B 3C 81 " +
                "48 8B 0D 2A 99 A4 04 E8 85 3B 5C 01 48 8B 0D 1E 99 A4 04 8B 98 DC 2F 10 00 E8 73 3B 5C 01 8D 14 BF 03 D2 8B 88 E0 2F 10 00 03 CB 48 8B 5C 24 30 3B D1 0F 96 C0 48 83 C4 20 5F C3"),
            ("start sound name", RvaStartName, "73 6E 64 5F 75 6E 69 71 75 65 5F 73 74 65 61 6D 5F 73 74 61 72 74 00"),
        };

        // SkipResults: state 12, the jackpot steps, the movie of the stage object and its skip code, the fade-out, the frame count
        private static readonly (string name, long rva, string pat)[] SkipSites =
        {
            ("state 12", RvaState12, "48 8B CB E8 1D 03 00 00 40 3A C6 0F 85 7D FE FF FF C7 83 44 04 00 00 04 00 00 00"),
            ("jackpot steps", RvaJackpot, "48 89 5C 24 08 48 89 74 24 10 48 89 7C 24 18 4C 89 74 24 20 55 48 8D 6C 24 F0 48 81 EC 10 01 00 00 48 8B F1 8B 89 90 04 00 00 85 C9 0F 84 CF 03 00 00 83 E9 01 0F 84 30 01 00 00 83 E9 01 74 60 83 F9 02 0F 85 1F 05 00 00"),
            ("jackpot movie start", 0x668511, "48 8B 0D 58 59 9A 04 E8 93 E5 41 01 45 33 F6 44 89 B6 94 04 00 00"),
            ("jackpot movie wait", 0x66827B, "48 8B 0D EE 5B 9A 04 E8 19 B9 41 01 84 C0 0F 85 E9 03 00 00 C7 86 90 04 00 00 02 00 00 00"),
            ("movie running", RvaMovieRunning, "83 B9 E4 03 00 00 00 0F 95 C0 C3"),
            ("movie start", RvaMovieStart, "48 8B 05 01 D8 73 03 81 B8 28 D3 00 00 31 01 00 00 75 25 C7 81 E4 03 00 00 01 00 00 00 45 33 C0 48 8B 0D F9 73 58 03 F3 0F 10 0D 71 E4 96 01 48 83 C1 38 E9 18 5A 54 FF C3"),
            ("movie update", RvaMovieUpdate,
                "48 83 EC 48 48 89 5C 24 50 48 89 6C 24 58 48 89 74 24 60 48 89 7C 24 40 48 8B F9 8B 89 E4 03 00 00 83 E9 01 0F 84 56 02 00 00 83 E9 01 74 66 83 F9 01 0F 85 DC 03 00 00 " +
                "C7 87 E4 03 00 00 00 00 00 00 C6 87 38 04 00 00 00 48 8B 0D 50 53 58 03 E8 BB 86 0B 00 48 85 C0 0F 84 B6 03 00 00 48 8B 0D 9B AA 73 03 BA 1C 00 00 00 48 8B 98 08 26 01 00 " +
                "E8 DA A3 03 00 48 8D 8B D8 10 00 00 84 C0 74 0A E8 0A F7 82 FF E9 89 03 00 00 E8 E0 F4 82 FF E9 7F 03 00 00 F3 0F 10 0D BB 64 3C 01 48 8B 0D C4 A9 73 03 E8 A7 0C 09 00 " +
                "48 8B 87 B0 04 00 00 48 85 C0 0F 84 B8 01 00 00 F6 40 0C 0E 0F 84 AE 01 00 00 48 8B 05 9E A9 73 03 C6 80 30 EC 00 00 01 48 8B 8F B0 04 00 00 F3 48 0F 2C A9 78 01 00 00 " +
                "E8 CA 49 79 00 B9 15 00 00 00 8D 58 FF E8 CD 33 E3 FF 84 C0 75 2A 48 8B 0D B2 B9 73 03 BA 01 00 00 00 E8 38 C3 9F FE 84 C0 75 15 48 8B 0D DD B9 73 03 BA 01 00 00 00 " +
                "E8 33 FB 9F FE 84 C0 74 42 48 8B 05 18 AC 73 03 80 B8 CA 46 01 00 00 75 32 8D 43 F6 3B E8 77 2B 80 BF 38 04 00 00 00 75 2B 48 8B 0D 88 44 58 03 45 33 C0 " +
                "F3 0F 10 0D FD B4 96 01 48 83 C1 38 E8 A4 2A 54 FF C6 87 38 04 00 00 01"),
            ("stage update calls the movie update", 0x1A8463B, "E8 C0 52 00 00"),
            ("fade out", RvaFadeOut, "48 89 5C 24 08 57 48 83 EC 20 33 FF F3 0F 11 49 34 89 79 30 48 8B D9 48 89 79 38 F3 0F 11 49 2C C6 41 1C 01 41 8B C8 E8 84 87 1A 01"),
            ("movie frame count", RvaFrames, "48 8B 89 38 01 00 00 48 85 C9 75 03 33 C0 C3 48 8B 01 48 FF A0 80 00 00 00"),
        };

        // the item log check: the reward tables (as DrawLane reads them) and the number of jackpot draws (2 x mult + 8)
        private static readonly (string name, long rva, string pat)[] TableSites =
        {
            ("lane tables", 0x5C9A20, "33 C9 E8 59 2C 2E 01 83 F8 06 75 09 48 8B 0D C5 90 A4 04 EB 3C 83 F8 07 75 09 48 8B 0D BF 90 A4 04 EB 2E 83 F8 08 75 09 48 8B 0D B9 90 A4 04 EB 20 83 F8 09 75 09 48 8B 0D B3 90 A4 04 EB 12 48 8B 0D 8A 90 A4 04 83 F8 0A 48 0F 44 0D A7 90 A4 04 8B D3 E8 88 8C E9 FF"),
            ("table row", 0x462700, "48 8B C1 3B 91 B8 00 00 00 72 03 33 C0 C3 48 8B 80 C8 00 00 00 48 63 CA 48 8B 04 C8 C3"),
            ("jackpot multiplier", RvaJackpotMult, "48 83 EC 28 48 8B 0D 95 9F A4 04 E8 F0 41 5C 01 0F B6 88 48 A5 26 00 33 C0 80 F9 02 0F 42 C1 48 8D 0D A2 CF 8C 03 8B 04 81 48 83 C4 28 C3"),
            ("jackpot draw count", 0x668527, "E8 84 14 F6 FF C7 86 90 04 00 00 01 00 00 00 48 8D BE 18 07 00 00 41 8D 5E 03 8D 04 45 08 00 00 00"),
        };

        // the item log check, jackpot forecast: the payout's gain index (3 hits: 2 + (cs+0x4A9 != 0)), its gain, AddGauge and
        // jackpot check, the threshold, the gain, AddGauge, the table row lookup
        private static readonly (string name, long rva, string pat)[] GaugeSites =
        {
            ("payout gain index", 0x66594E,
                "0F B6 86 4D 04 00 00 3C 03 75 24 48 8B 0D ?? ?? ?? ?? E8 ?? ?? ?? ?? 83 B8 EC 2F 10 00 02 74 06 FE 86 80 04 00 00 0F B6 86 4D 04 00 00 EB 07 " +
                "44 88 BE 80 04 00 00 0F B6 C8 41 8B DF 83 E9 01 74 12 83 F9 02 75 12 38 9E A9 04 00 00 0F 95 C3 03 D9 EB 05 BB 01 00 00 00"),
            ("payout gain and jackpot check", RvaPayoutGain,
                "48 8B 0D ?? ?? ?? ?? E8 ?? ?? ?? ?? 83 B8 EC 2F 10 00 03 74 0C 48 8B 0D ?? ?? ?? ?? E8 ?? ?? ?? ?? 48 8B 0D ?? ?? ?? ?? E8 ?? ?? ?? ?? " +
                "8B 8E 40 04 00 00 8B D3 48 8B 3D ?? ?? ?? ?? 44 8B 80 EC 2F 10 00 E8 ?? ?? ?? ?? 48 8B CF 8B D8 E8 ?? ?? ?? ?? 48 8B C8 8B D3 E8 ?? ?? ?? ?? " +
                "E8 ?? ?? ?? ?? 48 8D 8E A0 06 00 00 89 86 AC 04 00 00 E8 ?? ?? ?? ?? 48 8B 0D ?? ?? ?? ?? 8B F8 E8 ?? ?? ?? ?? 0F B7 98 E4 2F 10 00 " +
                "E8 ?? ?? ?? ?? 3B C3 77 5A 44 38 BE 4C 04 00 00 75 51 48 8B CE C6 86 A0 04 00 00 01"),
            ("gauge threshold", RvaThreshold,
                "48 83 EC 28 48 8B 0D ?? ?? ?? ?? E8 ?? ?? ?? ?? 8B 48 48 C1 E9 04 F6 C1 01 75 0A B8 F4 01 00 00 48 83 C4 28 C3 " +
                "48 8B 0D ?? ?? ?? ?? E8 ?? ?? ?? ?? 8B 48 48 B8 E8 03 00 00 C1 E9 05 F6 C1 01 B9 EE 02 00 00 0F 44 C1 48 83 C4 28 C3"),
            ("gauge gain", RvaGain,
                "48 89 5C 24 08 57 48 83 EC 20 8B DA 41 8B F8 33 D2 41 83 F8 03 0F 45 D1 48 8B 0D ?? ?? ?? ?? E8 ?? ?? ?? ?? 83 FF 03 0F B6 54 03 08 " +
                "48 8B 5C 24 30 8D 0C 12 0F 45 CA 8B C1 D1 E8 83 FF 02 0F 45 C1 48 83 C4 20 5F C3"),
            ("gauge add", RvaAddGauge,
                "48 89 5C 24 08 48 89 6C 24 10 48 89 74 24 18 57 48 83 EC 20 48 8B E9 8B F2 48 83 C1 08 FF 15 ?? ?? ?? ?? 85 F6 79 18 48 8D BD E4 2F 10 00 " +
                "8B C6 44 0F B7 07 F7 D8 44 3B C0 7D 04 33 C0 EB 23 E8 ?? ?? ?? ?? 0F B7 C8 48 8D BD E4 2F 10 00 0F B7 17 8D 04 16 3B C1 7E 07 " +
                "E8 ?? ?? ?? ?? EB 03 8D 04 16 48 8D 4D 08 66 89 07"),
            ("gain table row", RvaTableRow, "48 8B C1 3B 91 B8 00 00 00 72 03 33 C0 C3 48 8B 80 C8 00 00 00 48 63 CA 48 8B 04 C8 C3"),
        };

        // the item log check, the reward table the jackpot draws from: the jackpot draws (through DrawLane, into the item log),
        // DrawLane's row count from the function that picks the table, that function, and the season index it calls
        private static readonly (string name, long rva, string pat)[] SeasonSites =
        {
            ("jackpot draws", 0x6681EB,
                "E8 ?? ?? ?? ?? 8B 8E 98 04 00 00 8B F8 41 BE 04 00 00 00 3B C8 73 06 41 8D 5E 02 EB 0D 03 C0 BB 05 00 00 00 3B C8 41 0F 42 DE " +
                "48 8D 4D F0 E8 ?? ?? ?? ?? 8B D3 48 8D 4D F0 E8 ?? ?? ?? ?? 48 85 C0 75 25 41 3B DE 75 10 8D 47 FF BB 06 00 00 00 89 86 98 04 00 00 " +
                "EB 05 BB 05 00 00 00 8B D3 48 8D 4D F0 E8 ?? ?? ?? ?? 44 8B C3 48 8D 55 F0 48 8B CE E8 ?? ?? ?? ??"),
            ("DrawLane row count", 0x5C9A0A, "E8 ?? ?? ?? ?? 41 8B DF 8B A8 B8 00 00 00"),
            ("active reward table", RvaActiveTable,
                "48 83 EC 28 33 C9 E8 ?? ?? ?? ?? 8B C8 83 F8 06 75 0C 48 8B 05 ?? ?? ?? ?? 48 83 C4 28 C3 83 F9 07 75 0C 48 8B 05 ?? ?? ?? ?? 48 83 C4 28 C3 " +
                "83 F9 08 75 0C 48 8B 05 ?? ?? ?? ?? 48 83 C4 28 C3 83 F9 09 75 0C 48 8B 05 ?? ?? ?? ?? 48 83 C4 28 C3 " +
                "48 8B 05 ?? ?? ?? ?? 83 F9 0A 48 0F 44 05 ?? ?? ?? ?? 48 83 C4 28 C3"),
            ("season index", RvaSeason, "E9 ?? ?? ?? ??"),
            ("season index body", RvaSeasonBody,
                "48 8B 05 ?? ?? ?? ?? 48 05 80 51 05 00 74 56 48 8B 80 20 10 00 00 48 85 C0 74 4A 48 05 D0 6D 41 00 74 42 8B 00 83 F8 0A 77 3B 84 C9 74 39 " +
                "83 F8 0A 75 06 B8 03 00 00 00 C3 83 F8 09 75 06 B8 02 00 00 00 C3 83 F8 08 75 06 B8 01 00 00 00 C3 83 F8 07 75 06 B8 05 00 00 00 C3 " +
                "83 F8 06 75 08 B8 04 00 00 00 C3 33 C0 C3"),
        };

        // ---------- fast mode (1.1.0): the sites of each part ----------
        // FastWaits: the constructor writes the six waits (and is cSteamControl's: its vtable is checked separately), the
        // game copies them into the lock cs+0x46C after a key (0x454 / 0x45C), before the first key (0x458 / 0x460) and
        // after the result (0x468), counts the lock down only while it is above 0 and sets it to 0 when it went below
        private static readonly (string name, long rva, string pat)[] WaitSites =
        {
            ("constructor: the six waits", 0x66405B,
                "C7 83 54 04 00 00 00 00 80 3E C7 83 58 04 00 00 33 33 B3 3E C7 83 5C 04 00 00 33 33 B3 3E C7 83 60 04 00 00 CD CC CC 3E " +
                "C7 83 64 04 00 00 00 00 00 3F 48 C7 83 68 04 00 00 CD CC CC 3D"),
            ("constructor: vtable", 0x66400D, "48 8D 05 ?? ?? ?? ?? 48 89 01"),
            ("wait after a key", 0x6677B6, "F3 0F 10 83 54 04 00 00 EB 08 F3 0F 10 83 5C 04 00 00 F3 0F 11 83 6C 04 00 00"),
            ("wait before the first key", 0x6673ED, "F3 0F 10 83 58 04 00 00 EB 08 F3 0F 10 83 60 04 00 00 F3 0F 11 83 6C 04 00 00"),
            ("wait after the result", 0x667C3E, "8B 83 68 04 00 00 89 83 6C 04 00 00"),
            ("wait countdown", 0x666C64,
                "F3 0F 10 81 6C 04 00 00 48 8B D9 0F 29 BC 24 90 01 00 00 0F 57 FF 0F 2F C7 76 17 48 8B 05 ?? ?? ?? ?? F3 0F 5C 80 A0 00 00 00 " +
                "F3 0F 11 81 6C 04 00 00"),
            ("wait set to 0 below 0", 0x667C79, "0F 2F BB 6C 04 00 00 0F 29 B4 24 A0 01 00 00 72 06 89 BB 6C 04 00 00"),
        };
        // the six waits as the constructor writes them: 0.25, 0.35, 0.35, 0.40, 0.50, 0.10 s (cs+0x454 .. cs+0x468)
        private static readonly uint[] WaitBits = { 0x3E800000, 0x3EB33333, 0x3EB33333, 0x3ECCCCCD, 0x3F000000, 0x3DCCCCCD };

        // FastJackpot: the end of the result (a jackpot: state 11 then 12; a bonus type or an event: state 11 then 4) sets
        // the 1 s of state 11; state 11 only counts cs+0x474 down, then goes to the next state and runs the mode change; the
        // jackpot (state 12 -> its steps) draws one item each time cs+0x494 went below 0 and sets it to 0.4 s again
        private static readonly (string name, long rva, string pat)[] JackpotSites =
        {
            ("result end: jackpot", 0x667C2E,
                "0F 2F BB 74 04 00 00 76 3D 80 BB A0 04 00 00 01 8B 83 68 04 00 00 89 83 6C 04 00 00 0F 85 CE 00 00 00 " +
                "C7 83 44 04 00 00 0B 00 00 00 C7 83 48 04 00 00 0C 00 00 00 89 BB 90 04 00 00 C7 83 74 04 00 00 00 00 80 3F"),
            ("result end: bonus type or event", 0x667D8B, "C7 83 44 04 00 00 0B 00 00 00 C7 83 48 04 00 00 04 00 00 00 E9 C6 FE FF FF"),
            ("state 11", RvaState11,
                "48 8B 05 ?? ?? ?? ?? F3 0F 10 83 74 04 00 00 F3 0F 5C 80 A0 00 00 00 0F 2F C7 F3 0F 11 83 74 04 00 00 0F 83 AD FE FF FF " +
                "8B 83 48 04 00 00 48 8B CB 89 83 44 04 00 00 89 BB 48 04 00 00 E8"),
            ("state 12", RvaState12, "48 8B CB E8 1D 03 00 00 40 3A C6 0F 85 7D FE FF FF C7 83 44 04 00 00 04 00 00 00"),
            ("jackpot steps", RvaJackpot,
                "48 89 5C 24 08 48 89 74 24 10 48 89 7C 24 18 4C 89 74 24 20 55 48 8D 6C 24 F0 48 81 EC 10 01 00 00 48 8B F1 8B 89 90 04 00 00 " +
                "85 C9 0F 84 CF 03 00 00 83 E9 01 0F 84 30 01 00 00 83 E9 01 74 60"),
            ("jackpot draw wait", RvaDrawWait,
                "48 8B 05 ?? ?? ?? ?? 0F 57 C0 F3 0F 10 8E 94 04 00 00 F3 0F 5C 88 A0 00 00 00 0F 2F C8 F3 0F 11 8E 94 04 00 00 0F 83 9D 04 00 00 " +
                "FF 8E 98 04 00 00 C7 86 94 04 00 00 CD CC CC 3E"),
        };

        // FastResult: the result (state 10) waits until the three lane animations are done (time / length >= 1.0); the
        // payout restarts them (kind 0: length 0.1 s); their update moves the time up to the length and then sets the end
        // value; the constructor builds the three with the lane animation vtable
        private static readonly (string name, long rva, string pat)[] ResultSites =
        {
            ("result: lane animations done", RvaState10,
                "48 8B 05 ?? ?? ?? ?? 8B F7 F3 0F 10 83 74 04 00 00 F3 0F 5C 80 A0 00 00 00 F3 0F 11 83 74 04 00 00 0F 1F 00 8B C6 48 6B C8 58 " +
                "48 81 C1 18 05 00 00 48 03 CB E8 ?? ?? ?? ?? 84 C0 74 09 FF C6 83 FE 03 72 E0 EB 4C"),
            ("lane animation done", RvaLaneDone, "F3 0F 10 49 30 0F 57 C0 0F 2F C8 76 15 F3 0F 10 41 2C F3 0F 5E C1 0F 2F 05 ?? ?? ?? ?? 73 03 32 C0 C3 B0 01 C3"),
            ("lane animation step", RvaLaneStep,
                "48 89 5C 24 08 48 89 74 24 10 57 48 83 EC 20 48 8B 05 ?? ?? ?? ?? 48 8B D9 F3 0F 10 59 20 F3 0F 10 41 28 0F 2E D8 " +
                "F3 0F 10 A0 A0 00 00 00 F3 0F 10 49 2C F3 0F 10 51 30 75 0A 0F 2E CA 75 05 40 B7 01 EB 03 40 32 FF 0F 2F CA C6 41 34 00 " +
                "BE 01 00 00 00 72 0F 0F B6 41 34 0F 2F C3 0F 47 C6 88 41 34 EB 23 F3 0F 58 CC 0F 2F CA F3 0F 11 49 2C 72 08 F3 0F 11 51 2C"),
            ("lane animation update", RvaLaneUpdate, "40 53 48 83 EC 20 48 8B D9 E8 ?? ?? ?? ?? 48 8B 4B 40 48 85 C9 74 15 F6 41 0C 0E 74 0F F3 0F 10 4B 20"),
            ("lane animation object", RvaLaneNew, "C6 41 08 00 48 8D 05 ?? ?? ?? ?? 48 89 41 10 33 D2 48 89 51 20 48 8D 05 ?? ?? ?? ?? 48 89 51 28 89 51 30 88 51 34 48 89 41 18 48 8D 05 ?? ?? ?? ?? 48 89 01"),
            ("constructor: the three lanes", 0x664121, "48 8D BB 18 05 00 00 BE 03 00 00 00 0F 1F 00 48 8B CF E8 ?? ?? ?? ?? 48 83 C7 58 48 83 EE 01 75 EE"),
            ("payout restarts the lanes", 0x665DEA, "48 8D 9E 18 05 00 00 48 8B CB E8 ?? ?? ?? ?? 48 83 C3 58 48 83 EF 01 75 EE"),
            ("lane restart", RvaLaneRestart, "48 8B 01 33 D2 44 8D 42 FF 48 FF 60 28"),
            ("lane animation start", RvaLaneStart, "48 89 5C 24 08 48 89 74 24 10 57 48 83 EC 20 41 8B F8 8B F2 48 8B D9 E8 ?? ?? ?? ?? 83 FE 01 75"),
            ("animation start", RvaAnimStart, "45 33 C9 41 83 F8 FF 41 8B C1 41 0F 45 C0 89 41 3C 83 FA 03 0F 84 89 00 00 00 7E 6E"),
            ("animation start, kind 0: 0.1 s", 0x5872BA, "F3 0F 10 41 20 4C 89 49 28 44 88 49 34 C7 41 30 CD CC CC 3D F3 0F 11 41 24 89 51 38 C3"),
        };

        // FastEvents: state 4 waits for an event until its phase is 2; the event phases at the end of every update (phase 1:
        // events 3 and 4 count down the 3 s timer cs+0x788, and any event ends when cs+0x78C == 1); the function the hunter's
        // action calls to end an event; the bonus-time changes clear cs+0x78C when they queue their event (5, 1, 6, 2)
        private static readonly (string name, long rva, string pat)[] EventSites =
        {
            ("state 4 waits for the event", RvaState4,
                "39 BB 78 07 00 00 75 24 48 8B CB E8 C3 F5 FF FF 8B 83 58 04 00 00 BE 05 00 00 00 89 83 6C 04 00 00 89 B3 44 04 00 00 " +
                "E9 4B 0D 00 00 83 BB 7C 07 00 00 02 0F 85 43 0D 00 00"),
            ("event phases", RvaEventTail,
                "8B 8B 7C 07 00 00 83 E9 01 0F 84 8E 00 00 00 83 F9 01 0F 84 7C 00 00 00 48 39 BB A0 07 00 00 0F 86 BC 00 00 00 " +
                "8B 83 90 07 00 00 89 83 78 07 00 00 48 8B 93 A0 07 00 00 48 8D 42 FF 48 85 C0 74 28 48 8D 8B 94 07 00 00 0F 1F 44 00 00 " +
                "8B 01 48 FF C7 89 41 FC 48 8D 49 04 48 8B 93 A0 07 00 00 48 8D 42 FF 48 3B F8 72 E4 48 8D 42 FF 48 89 83 A0 07 00 00 " +
                "8B 83 78 07 00 00 83 E8 03 89 B3 7C 07 00 00 83 F8 01 77 59 C7 83 88 07 00 00 00 00 40 40 EB 4D 48 89 BB 78 07 00 00 EB 44 " +
                "8B 83 78 07 00 00 83 E8 03 83 F8 01 77 23 F3 0F 10 83 88 07 00 00 F3 0F 5C C6 0F 2F C7 F3 0F 11 83 88 07 00 00 73 0A " +
                "C7 83 7C 07 00 00 02 00 00 00 80 BB 8C 07 00 00 01 75 0A C7 83 7C 07 00 00 02 00 00 00"),
            ("event done", RvaEventDone, "C6 81 8C 07 00 00 01 C3"),
            ("event 5 queued", 0x668D82, "C6 86 8C 07 00 00 00"),
            ("event 1 queued", 0x668DFE, "C6 86 8C 07 00 00 00"),
            ("event 6 queued", 0x6652C0, "C6 83 8C 07 00 00 00"),
            ("event 2 queued", 0x6652FC, "C6 83 8C 07 00 00 00"),
        };

        // the GUI event queue: the function that adds an event (count + 1, entry = queue + (count - 1) * 0x80, no size
        // check); the payout and the jackpot draws add theirs to [sMhGUI] + 0x4F60
        private static readonly (string name, long rva, string pat)[] QueueSites =
        {
            ("GUI event add", RvaGuiPush, "48 89 5C 24 08 48 89 6C 24 10 48 89 74 24 18 57 48 83 EC 60 48 FF 81 00 40 00 00 48 8B FA 48 8B 99 00 40 00 00 48 C1 E3 07 48 03 D9"),
            ("payout: sMhGUI", 0x665B93, "48 8B 1D ?? ?? ?? ??"),
            ("payout: its GUI event", 0x665C24, "48 8D 8B 60 4F 00 00 48 8D 55 87 E8 ?? ?? ?? ??"),
            ("jackpot draw: sMhGUI", 0x6682AD, "48 8B 1D ?? ?? ?? ??"),
            ("jackpot draw: its GUI event", 0x668349, "48 8D 8B 60 4F 00 00 48 8D 54 24 30 E8 ?? ?? ?? ??"),
        };

        // 1.1.1, the reward pop-ups: the screen's constructor (its vtable; 19 pop-ups of 0xD8 bytes from +0x2B08 with 10 s and
        // 5 s; the list of waiting rewards, 19 entries of 0x18 bytes from +0x3B10, its count +0x3CD8 = 0; the status panel at
        // +0x3EE0), the add (count + 1, entry = +0x3B10 + (count - 1) * 0x18, no size check), the pop-up update (19 pop-ups,
        // an entry is taken only while the count is above 0), the clear, the start handler (hides the status panel at +0x3EE0),
        // the status panel's constructor (vtable, +0x8 .. +0x20 = 0), hide (+0x18, +0x20, +0x10) and setup (+0x8 = the screen,
        // +0x18 and +0x10 from the screen's layout), the screen's open ([sFacility] + 0xB18 = cs+0x7D0 = the screen, then the
        // setup), the lookup of a GUI in sMhGUI's list (the start event; GiveReward has the same loop), the two GUI events and
        // their calls, the payout's call of GiveReward (the jackpot draw's call is checked in CheckFast)
        private static readonly (string name, long rva, string pat)[] PopupSites =
        {
            ("screen constructor: vtable", 0xAD2A54, "48 8D 05 ?? ?? ?? ?? 48 89 03"),
            ("screen constructor: 19 pop-ups", 0xAD2B18, "BE 13 00 00 00 4C 8D B3 08 2B 00 00 48 89 74 24 68 49 8D 7E 20 8B EE 4C 8D 2D"),
            ("screen constructor: pop-up times 10 s and 5 s", 0xAD2B50, "4D 89 2E 48 8D 4F 40 C7 47 E8 00 00 20 41 C7 47 EC 00 00 A0 40"),
            ("screen constructor: waiting list, its count, status panel", 0xAD2BBF,
                "48 8D BB 10 3B 00 00 48 8B CF E8 ?? ?? ?? ?? 48 83 C7 18 48 83 EE 01 75 EE 4C 89 A3 D8 3C 00 00 48 8D 8B E0 3E 00 00"),
            ("screen constructor: status panel constructor", 0xAD2C61, "E8 ?? ?? ?? ??"),
            // 1.2.1: the first 10 bytes are not compared: QuietRankSixDraws hooks this function, and its jump stays there
            // after this plugin is reloaded while the game runs (InstallQuietHook checks them itself)
            ("waiting list add", RvaPopupAdd,
                "?? ?? ?? ?? ?? ?? ?? ?? ?? ?? 48 89 74 24 18 57 41 56 41 57 48 83 EC 30 4C 8B F2 4C 8B F9 8B 52 08 41 8B 7E 0C 41 8B 76 10 41 8B 6E 14 " +
                "48 FF 81 D8 3C 00 00 48 8B 81 D8 3C 00 00 4C 8D 04 40 4A 8D 1C C1 48 8D 8B F8 3A 00 00"),
            ("pop-up update: first pop-up", 0xAD43CA, "48 8D B9 58 2B 00 00"),
            ("pop-up update: 19 pop-ups, then the count", 0xAD4522,
                "41 FF C6 48 81 C7 D8 00 00 00 41 83 FE 13 0F 82 ?? ?? ?? ?? 0F 28 74 24 70 4C 8B AC 24 B8 00 00 00 4D 39 A7 D8 3C 00 00 0F 86"),
            ("screen update calls the pop-up update", 0xAD4387, "E8 ?? ?? ?? ??"),
            ("waiting list clear", RvaPopupClear,
                "48 89 5C 24 08 48 89 6C 24 10 48 89 74 24 18 57 48 83 EC 20 48 8B F1 48 8D 99 48 2B 00 00 BF 13 00 00 00 33 ED 48 8B 4B 10 33 D2 E8 ?? ?? ?? ?? " +
                "89 2B 89 6B 08 40 88 6B 0C 48 8D 9B D8 00 00 00 48 83 EF 01 75 DF 48 89 AE D8 3C 00 00"),
            ("start handler hides the status panel", RvaStartHandler + 0x45, "48 8D 8B E0 3E 00 00 48 83 C4 20 5B E9 ?? ?? ?? ??"),
            ("status panel hide", RvaStatusHide,
                "40 53 48 83 EC 20 48 8B D9 33 D2 48 8B 49 18 E8 ?? ?? ?? ?? 48 8B 4B 20 33 D2 E8 ?? ?? ?? ?? 48 8B 43 10 C6 80 73 01 00 00 01 48 83 C4 20 5B C3"),
            ("status panel constructor", RvaStatusCtor + 0x1E,
                "45 33 E4 48 8D 05 ?? ?? ?? ?? 48 8B F1 48 89 01 4C 89 61 08 48 8D 79 28 4C 89 61 10 41 8D 5C 24 06 4C 89 61 18 4C 89 61 20"),
            ("status panel setup", RvaStatusSetup + 0x25,
                "48 89 51 08 48 8B F1 48 8B 82 A0 02 00 00 48 85 C0 74 07 48 8B 80 58 01 00 00 48 89 41 18 48 8B 82 A0 02 00 00 48 85 C0 74 09 " +
                "48 8B 88 38 02 00 00 EB 02 33 C9 48 89 4E 10"),
            ("screen open: cs+0x7D0", RvaScreenOpen + 0x17, "48 8B 3D ?? ?? ?? ?? 48 8B D9 48 39 8F 18 0B 00 00"),
            ("screen open: status panel setup", 0xAD3B7F, "48 8D 8B E0 3E 00 00 48 8B D3 E8 ?? ?? ?? ??"),
            ("GUI lookup", RvaGuiFind,
                "48 89 5C 24 08 48 89 74 24 10 57 48 83 EC 20 33 DB 48 8B F9 39 99 68 02 00 00 76 30 0F 1F 40 00 48 8B 87 78 02 00 00 48 8B 34 D8 48 8B CE " +
                "48 8B 06 FF 50 20 48 8B C8 8B 05 ?? ?? ?? ?? 39 41 34 74"),
            ("GiveReward: sMhGUI", 0x66632D, "48 8B 3D ?? ?? ?? ??"),
            ("GiveReward: finds the screen", 0x666384,
                "39 9F 68 02 00 00 76 2D 0F 1F 40 00 48 8B 87 78 02 00 00 4C 8B 34 D8 49 8B CE 49 8B 06 FF 50 20 8B 0D ?? ?? ?? ?? 39 48 34 74"),
            ("GiveReward: its GUI event", 0x6663CB, "48 8D 05 ?? ?? ?? ??"),
            ("reward event call", RvaRewardCall, "48 8B D1 49 8B 08 48 85 C9 74 09 48 83 C2 08 E9 ?? ?? ?? ??"),
            ("start event: finds the screen, its GUI event", 0x668922, "E8 ?? ?? ?? ?? 4C 8B C0 48 8D 4C 24 20 48 8B D7 E8 ?? ?? ?? ?? 48 8D 05 ?? ?? ?? ??"),
            ("start event call", RvaStartCall, "49 8B 08 48 85 C9 0F 85 ?? ?? ?? ?? C3"),
            ("payout calls GiveReward", 0x6661A9, "E9 ?? ?? ?? ??"),
        };

        // 1.1.2, FastPopups: the screen's constructor builds the 19 pop-ups (vtable, slide, ease, 10 s at +0x8, 5 s at +0xC);
        // the pop-up update counts the time left down with the screen's time step (+0x68) and starts the fade below 0, reads
        // +0x8 (every rank) and +0xC (ranks 4 and 6, and rank 5) when it places a pop-up and then halves every longer one; the
        // fade's end event 3 sets state 4
        private static readonly (string name, long rva, string pat)[] FastPopupSites =
        {
            ("pop-up constructor: vtable, slide, ease, times 10 s / 5 s", 0xAD2B2F,
                "4C 8D 2D ?? ?? ?? ?? 48 8D 35 ?? ?? ?? ?? 4C 8D 3D ?? ?? ?? ?? 48 8D 1D ?? ?? ?? ?? 0F 1F 44 00 00 4D 89 2E 48 8D 4F 40 " +
                "C7 47 E8 00 00 20 41 C7 47 EC 00 00 A0 40 4C 89 7F F0 48 89 77 F8"),
            ("pop-up constructor: ease", 0xAD2B94, "E8 ?? ?? ?? ?? 48 89 5F F8 4D 8D B6 D8 00 00 00"),
            ("pop-up update: fade end callback", 0xAD43E5, "4C 8D 2D ?? ?? ?? ?? 4C 8B F9 8B DE 45 8B F4 0F 57 FF"),
            ("pop-up update: states and time step", 0xAD4400,
                "8B 4F F8 F3 41 0F 10 77 68 83 E9 01 0F 84 FD 00 00 00 83 E9 01 74 4C 83 E9 01 0F 84 E1 00 00 00"),
            ("pop-up update: countdown, fade below 0", 0xAD4463,
                "F3 0F 10 47 F0 F3 0F 5C C6 0F 2F C7 F3 0F 11 47 F0 0F 83 87 00 00 00 48 8B 0F BA 03 00 00 00 C7 47 F8 03 00 00 00 E8"),
            ("pop-up update: shown time +0x8", 0xAD4911,
                "49 69 F2 D8 00 00 00 49 8D 97 10 3B 00 00 BB 55 42 0F 00 42 8B 84 3E 10 2B 00 00 42 89 84 3E 48 2B 00 00 " +
                "42 C7 84 3E 50 2B 00 00 01 00 00 00"),
            ("pop-up update: shown time +0xC (ranks 4..6)", 0xAD495C,
                "8B 4A 10 85 C9 74 5C 83 E9 03 74 44 83 E9 01 74 0A 83 E9 01 74 28 83 F9 01 75 55 42 8B 84 3E 14 2B 00 00 BB 58 42 0F 00 " +
                "42 89 84 3E 48 2B 00 00 42 C7 84 3E 4C 2B 00 00 00 00 80 40 EB 32 42 8B 84 3E 14 2B 00 00 42 89 84 3E 48 2B 00 00 EB 20"),
            ("pop-up update: halving", 0xAD4AC3,
                "F3 0F 10 0D ?? ?? ?? ?? 48 8D 41 FF 49 89 87 D8 3C 00 00 49 8D 87 F8 2C 00 00 F3 42 0F 10 84 3E 48 2B 00 00 " +
                "66 0F 1F 84 00 00 00 00 00 F3 0F 10 90 50 FE FF FF 0F 2F D0 76 0C F3 0F 59 D1"),
            ("pop-up fade end: event 3 -> state 4", RvaFadeEndCall, "41 83 38 03 75 0B 48 8B 41 08 C7 40 48 04 00 00 00 C3"),
        };

        // 1.1.2, FastTalk: the bonus-time changes 3 and 2 ask sPlayer for facility action 0x29 (sub 3 / 1); the hunter's camera
        // code plays the camera for it; the camera starts with time left = entry+0xC * entry+8 and counts it down; the camera
        // check (the master hunter's camera controller); the GUI suppression, whole (the scene checks: the camera, the stage,
        // sMhGUI, the NPC check, the five stage checks; then the flags, the hide masks, the jackpot movie; result 3 shuts the
        // input); the GUI base update (result 3 clears +0x22C1, the input bytes at its end); the focus (the level, its store,
        // the input given through the accept check); the screen's priority 4 and flag 0x4000; state 8 from the cancel check to
        // key 0 (no other input check before the keys, whose code reads cs+0x483 next to the real key)
        private static readonly (string name, long rva, string pat)[] TalkSites =
        {
            ("bonus time 3 asks for facility action 0x29, 3", 0x668DCC, "48 8B 0D ?? ?? ?? ?? BA 29 00 00 00 44 8D 42 DA E8"),
            ("bonus time 2 asks for facility action 0x29, 1", 0x668E4F, "48 8B 0D ?? ?? ?? ?? BA 29 00 00 00 44 8D 42 D8 E8"),
            ("the hunter's camera for facility action 0x29", 0x1289E56,
                "48 8B 15 ?? ?? ?? ?? 48 8B F9 83 BA EC AF 00 00 29 0F 85 ?? ?? ?? ?? 80 BA 04 B0 00 00 00 0F 84 ?? ?? ?? ?? 8B 92 F8 AF 00 00"),
            ("camera start: time left", 0x11A232D,
                "44 89 AD A8 13 00 00 4A 8B 0C EE 48 89 8D B0 13 00 00 F3 0F 10 41 0C F3 0F 59 41 08 F3 0F 11 85 B8 13 00 00"),
            ("camera update counts down", 0x11A8C1F, "F3 0F 10 87 B8 13 00 00"),
            ("camera check (hunter)", RvaCamBusy,
                "48 83 EC 28 48 8B 0D ?? ?? ?? ?? E8 ?? ?? ?? ?? 48 85 C0 74 15 48 8B 88 08 26 01 00 48 85 C9 74 09 48 83 C4 28 E9 ?? ?? ?? ?? 32 C0 48 83 C4 28 C3"),
            ("camera check (controller)", RvaCamBusyCtl,
                "48 8B 81 90 13 00 00 48 85 C0 74 27 F6 40 0C 0E 74 21 80 B8 E9 01 00 00 00 75 15 0F 57 C0 0F 2F 81 B8 13 00 00 76 09 0F 2F 81 C0 13 00 00 73 03 B0 01 C3 32 C0 C3"),
            ("master hunter", RvaMasterHunter,
                "45 33 C9 4C 8D 41 50 66 0F 1F 84 00 00 00 00 00 33 D2 49 8B C0 83 38 00 7D 0D FF C2 48 83 C0 04 83 FA 02 72 F0 EB 0D 49 8B 40 F8 48 39 81 40 AE 00 00 " +
                "74 13 41 FF C1 49 81 C0 40 07 00 00 41 83 F9 18 72 CC 33 C0 C3 49 8B 40 08 48 85 C0 74 06 F6 40 0C 0E 75 02 33 C0 C3"),
            ("NPC check", RvaNpcBusy, "83 B9 6C 0C 00 00 00 75 15 83 B9 B8 0C 00 00 00 7D 0C 83 B9 D8 0C 00 00 00 7D 03 32 C0 C3 B0 01"),
            ("stage check +0xF8", 0x1A83B70, "83 B9 F8 00 00 00 00 0F 95 C0 C3"),
            ("stage check +0x228", 0x1A83AD0, "83 B9 28 02 00 00 00 0F 95 C0 C3"),
            ("stage check +0x3B8", 0x1A83B60, "83 B9 B8 03 00 00 00 0F 95 C0 C3"),
            ("stage check +0x49C", 0x1A83AC0, "83 B9 9C 04 00 00 00 0F 95 C0 C3"),
            ("stage check +0x444", 0x1A83B80, "83 B9 44 04 00 00 00 0F 95 C0 C3"),
            ("movie running", RvaMovieRunning, "83 B9 E4 03 00 00 00 0F 95 C0 C3"),
            ("GUI hide masks", RvaHideMask,
                "F2 0F 10 81 68 50 01 00 8B 02 F2 0F 11 44 24 08 21 44 24 08 8B 42 04 21 44 24 0C 48 8D 44 24 08 F2 0F 10 44 24 08 33 C9 F2 0F 11 44 24 08 66 90 " +
                "83 38 00 75 0E FF C1 48 83 C0 04 83 F9 02 72 F0 32 C0 C3 B0 01 C3"),
            ("GUI suppression", RvaSuppress,
                "48 89 5C 24 18 57 48 83 EC 20 8B 91 98 22 00 00 40 32 FF 8B C2 48 8B D9 C1 E8 0A A8 01 0F 85 E6 00 00 00 48 8B 0D C6 F6 20 03 48 89 6C 24 30 48 " +
                "89 74 24 38 E8 D7 F3 B0 FF 48 8B 0D 20 91 05 03 0F B6 F0 83 79 58 01 77 10 48 8B 0D E0 F8 20 03 40 38 B9 92 47 01 00 74 03 40 B7 01 48 8B 0D 3D " +
                "9E 05 03 E8 88 1B B7 FF 48 8B 0D F1 90 05 03 0F B6 E8 E8 E9 ED AC FF 84 C0 75 40 48 8B 0D DE 90 05 03 E8 39 ED AC FF 84 C0 75 30 48 8B 0D CE 90 " +
                "05 03 E8 B9 ED AC FF 84 C0 75 20 48 8B 0D BE 90 05 03 E8 09 ED AC FF 84 C0 75 10 48 8B 0D AE 90 05 03 E8 B9 ED AC FF 84 C0 74 02 B0 01 40 84 F6 " +
                "48 8B 74 24 38 75 2A 40 84 FF 75 25 40 84 ED 75 20 84 C0 75 1C 48 8B 05 54 F8 20 03 40 38 A8 9B 47 01 00 75 0C 81 A3 98 22 00 00 FF FE FF FF EB " +
                "0D 81 8B 98 22 00 00 00 01 00 00 40 B7 01 8B 93 98 22 00 00 48 8B 6C 24 30 8B C2 8B CA C1 E8 0B A8 01 74 1D 48 8B 05 8D F4 20 03 80 B8 EE D2 00 " +
                "00 00 74 0D 0F BA E9 09 40 B7 01 89 8B 98 22 00 00 8B C1 C1 E8 10 A8 01 74 1D 48 8B 05 EF F7 20 03 80 B8 C9 46 01 00 00 74 0D 0F BA E9 11 40 B7 " +
                "01 89 8B 98 22 00 00 48 8B 0D D2 F7 20 03 48 8D 93 60 1D 00 00 E8 56 AB B2 FF 84 C0 74 0D 81 8B 98 22 00 00 00 00 00 08 40 B7 01 8B 83 9C 22 00 " +
                "00 C1 E8 05 A8 01 74 2A 48 8B 0D D1 8F 05 03 E8 2C EC AC FF 84 C0 74 1A 81 A3 98 22 00 00 FF FC FD F7 B8 03 00 00 00 48 8B 5C 24 40 48 83 C4 20 " +
                "5F C3 8B 83 9C 22 00 00 C1 E8 09 A8 01 74 2A 48 8B 0D 6A F7 20 03 E8 15 AF B2 FF 84 C0 74 1A 81 A3 98 22 00 00 FF FC FD F7 B8 01 00 00 00 48 8B " +
                "5C 24 40 48 83 C4 20 5F C3 8B 83 9C 22 00 00 C1 E8 0E A8 01 74 10 48 8B 0D 63 8F 05 03 E8 8E EC AC FF 84 C0 75 92 40 84 FF 74 2B 8B 8B 98 22 00 " +
                "00 8B C1 C1 E8 19 A8 01 74 BF 81 E1 FF FC FD F7 B8 03 00 00 00 89 8B 98 22 00 00 48 8B 5C 24 40 48 83 C4 20 5F C3 48 8B 5C 24 40 33 C0 48 83 C4 " +
                "20 5F C3"),
            ("GUI update: result 3 shuts the input", 0x1FB6B9E, "E8 ?? ?? ?? ?? 89 44 24 50 44 8B E8 83 F8 03 75 14 45 32 E4 33 D2 48 8B CB 44 88 A3 C1 22 00 00 E8"),
            ("GUI update: input bytes", 0x1FB712F,
                "83 BB 04 1D 00 00 03 0F B6 BB C1 22 00 00 48 8B 6C 24 58 74 11 40 38 BB C2 22 00 00 74 08 48 8B CB E8 ?? ?? ?? ?? 48 8B 03 48 8B CB 40 88 BB C2 22 00 00 " +
                "C6 83 C1 22 00 00 00"),
            ("GUI focus: level", 0x1AEAA30,
                "4C 8B 02 41 8B 80 98 22 00 00 A9 11 00 00 80 74 1D C1 E8 03 A8 01 74 16 41 8B 80 C0 1C 00 00 85 C0 74 0B 83 FE 29 74 04 3B F0 73 02 8B F0"),
            ("GUI focus: level stored", 0x1AEAAF2, "89 B5 AC 47 01 00 85 F6 74 75"),
            ("GUI focus: input given", 0x1AEAB40,
                "48 8B 2F 8B 85 98 22 00 00 C1 E8 03 A8 01 74 15 8B D6 48 8B CD E8 ?? ?? ?? ?? 84 C0 74 07 C6 85 C1 22 00 00 01"),
            ("GUI accepts a level", RvaGuiAccepts,
                "39 91 C0 1C 00 00 74 2F 4C 8B 89 D8 20 00 00 33 C0 4D 85 C9 74 1E 44 8B C0 0F 1F 80 00 00 00 00 42 39 94 81 B8 20 00 00 74 0D FF C0 44 8B C0 4D 3B C1 72 EC 32 C0 C3 B0 01 C3"),
            ("screen: priority 4", 0xAD2CF0, "C7 83 C0 1C 00 00 04 00 00 00"),
            ("screen: no input in the jackpot movie (0x4000)", 0xAD2D91, "81 8B 9C 22 00 00 00 40 00 00"),
            ("state 8: the cancel check", 0x667441, "E8 5A F4 94 01 84 C0 0F 84 23 02 00 00"),
            ("state 8: from the cancel check to key 0", 0x667671,
                "48 8B 0D D8 C2 9A 04 41 B7 FF E8 30 65 52 01 BE 05 00 00 00 8B 48 48 C1 E9 04 F6 C1 01 74 30 48 8B 8B D0 07 00 00 45 33 C0 8B D6 E8 BF F1 94 01 " +
                "84 C0 75 16 48 8B 8B D0 07 00 00 8D 56 54 45 33 C0 E8 F9 EC 94 01 84 C0 74 05 41 B6 01 EB 03 45 32 F6 0F B6 43 10 F6 D0 A8 01 74 23 48 8B CB E8 " +
                "5B F4 FF FF 84 C0 75 0E"),
        };

        // The optional menu mod (ModMenu) switches _config.Enabled through SetEnabled and reads _ready by reflection; keep the names.
        private Config _config;
        private long _exe;
        private bool _ready;         // every key-press site as expected: the plugin may write the key byte
        private bool _costOk;        // the fuel cost can be computed as the game does
        private bool _restartOk;     // AutoRestart may call the start code
        private bool _skipOk;        // SkipResults may call the skip code
        private bool _tablesOk;      // the reward tables can be read for the item log check
        private bool _gaugeOk;       // the item log check may work out whether a round can reach a jackpot
        private bool _seasonOk;      // the item log check may count only the reward table the jackpot draws from
        private uint _mult0 = 1, _mult1 = 10;   // the table as the game ships it (1.2.0: the fallback; the live table is read each time)
        // 1.2.0, FuelMultiplier: its start check; the value written into the table's second entry (0: none written by this
        // plugin, the entry is the game's 10); the entry as read in the last frame (for the status text)
        private bool _multOk;
        private string _multNote = "not checked";
        private int _multWritten;
        private int _multLive = 10;
        private const int GameMult = 10, MultMax = 1000;
        private static readonly long[] MultReaders = { 0x5C991F, 0x5C9B7C, 0x5C99CF, 0x5CA015, 0x5C944A };   // lea reg, [table]
        private string _notReady = "not checked", _restartNote = "not checked", _skipNote = "not checked", _tablesNote = "not checked",
                       _gaugeNote = "not checked", _seasonNote = "not checked";
        // fast mode: the start check of each part (FastWaits, FastJackpot's two game waits, FastResult, FastEvents) and of the
        // GUI event queue check
        private bool _waitsOk, _jackpotOk, _resultOk, _eventsOk, _queueOk;
        private string _waitsNote = "not checked", _jackpotNote = "not checked", _resultNote = "not checked", _eventsNote = "not checked",
                       _queueNote = "not checked";
        // 1.1.1: the reward pop-up list check (the Steamworks screen, its list of waiting rewards and its status panel as
        // expected), and the jackpot hold (that check and FastJackpot's check of the draw wait)
        private bool _popupOk, _holdOk;
        private string _popupNote = "not checked";
        // 1.1.2: FastPopups (the pop-ups as the screen builds them, their shown times as the screen reads them) and FastTalk
        // (the hunter's camera after a bonus-time change, the GUI suppression and focus as the game decides them)
        private bool _fastPopupsOk, _talkOk;
        private string _fastPopupsNote = "not checked", _talkNote = "not checked";
        private long _imageSize;     // SizeOfImage of the game (the vtables of the status panel's parts are inside it)
        private HotKey _toggle;

        // the game's functions, called only after the start checks of their feature passed
        private delegate* unmanaged<nint, nint, void> _fnSound;          // RvaSound(cs, name): posts the sound event
        private delegate* unmanaged<nint, void> _fnStart;                // RvaStartFn(cs): chatter(0) and the start event
        private delegate* unmanaged<nint, float, int, void> _fnFadeOut;  // RvaFadeOut(fade, seconds, 0)
        private delegate* unmanaged<nint, int> _fnFrames;                // RvaFrames(movie): the number of frames

        // ---------- safe memory access (own process) ----------
        [DllImport("kernel32.dll", SetLastError = false)]
        private static extern bool ReadProcessMemory(IntPtr process, IntPtr address, void* buffer, nint size, out nint done);
        [DllImport("kernel32.dll", SetLastError = false)]
        private static extern bool WriteProcessMemory(IntPtr process, IntPtr address, void* buffer, nint size, out nint done);
        private static readonly IntPtr Self = new(-1);

        private static bool Plausible(long p) => p >= 0x10000 && p < 0x7FFF_FFFF_0000 && (p & 7) == 0;

        private static bool TryRead<T>(long address, out T value) where T : unmanaged
        {
            value = default;
            if (address < 0x10000 || address >= 0x7FFF_FFFF_0000) return false;
            T v;
            if (!ReadProcessMemory(Self, new IntPtr(address), &v, sizeof(T), out var n) || n != sizeof(T)) return false;
            value = v;
            return true;
        }

        private static bool TryReadBytes(long address, byte[] buf, int len)
        {
            if (address < 0x10000 || address >= 0x7FFF_FFFF_0000 || len <= 0 || len > buf.Length) return false;
            fixed (byte* p = buf) return ReadProcessMemory(Self, new IntPtr(address), p, len, out var n) && n == len;
        }

        // one value through WriteProcessMemory, then read back
        private static bool TryWrite<T>(long address, T value, out string error) where T : unmanaged
        {
            error = null;
            if (address < 0x10000 || address >= 0x7FFF_FFFF_0000) { error = "address out of range"; return false; }
            T v = value;
            if (!WriteProcessMemory(Self, new IntPtr(address), &v, sizeof(T), out var n) || n != sizeof(T)) { error = $"WriteProcessMemory failed (written {n})"; return false; }
            if (!TryRead(address, out T back)) { error = "read back failed"; return false; }
            if (!EqualityComparer<T>.Default.Equals(back, value)) { error = $"read back {back}, not {value}"; return false; }
            return true;
        }

        // target of a rip-relative instruction of length len whose rel32 is its last 4 bytes
        private static long Rel(long insn, int len) => TryRead(insn + len - 4, out int disp) ? insn + len + disp : 0;

        private static bool Matches(long address, string pat)
        {
            var toks = pat.Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var got = new byte[toks.Length];
            if (!TryReadBytes(address, got, got.Length)) return false;
            for (int i = 0; i < toks.Length; i++)
                if (toks[i] != "??" && got[i] != Convert.ToByte(toks[i], 16)) return false;
            return true;
        }

        // null when every site matches, else the first one that does not
        private string CheckSites((string name, long rva, string pat)[] sites)
        {
            foreach (var (name, rva, pat) in sites)
                if (!Matches(_exe + rva, pat)) return $"{name} at exe+0x{rva:X} is not as expected (another mod may have changed it)";
            return null;
        }

        private bool JumpTableIs(int state, long rva) => TryRead(_exe + RvaJumpTable + (state - 1) * 4, out int v) && v == rva;

        // ---------- own log ----------
        private readonly object _logLock = new();
        private StreamWriter _w;
        private string _logPath;

        private void OpenLog()
        {
            lock (_logLock)
            {
                if (_w != null) return;
                try
                {
                    var exe = Process.GetCurrentProcess().MainModule?.FileName;
                    var root = exe != null ? Path.GetDirectoryName(exe) : Environment.CurrentDirectory;
                    var dir = Path.Combine(root, "nativePC", "plugins", "CSharp", "SteamAutoPress", "logs");
                    Directory.CreateDirectory(dir);
                    _logPath = Path.Combine(dir, $"SteamAutoPress_{DateTime.Now:yyyy-MM-dd_HHmmss}.log");
                    var fs = new FileStream(_logPath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite);
                    _w = new StreamWriter(fs, new UTF8Encoding(false)) { AutoFlush = true };
                }
                catch (Exception e) { _w = null; Log.Warn($"[SteamAutoPress] could not open its own log file: {e.Message}"); }
            }
        }

        private void Write(string s)
        {
            lock (_logLock)
            {
                try { _w?.WriteLine($"{DateTime.Now:HH:mm:ss.fff} {s}"); } catch { }
            }
        }

        private readonly HashSet<string> _once = new();
        private void WriteOnce(string key, string s)
        {
            bool add;
            lock (_logLock) add = _once.Count < 2000 && _once.Add(key);   // also called from the render thread
            if (add) Write(s);
        }

        // ---------- load / unload ----------
        public PluginData Initialize() => new PluginData();

        public void OnLoad()
        {
            try
            {
                bool readOk = true;
                string cfgNote = null;
                try { _config = ConfigManager.GetConfig<Config>(this) ?? new Config(); }
                catch (Exception e) { readOk = false; _config = new Config(); cfgNote = $"could not read the config, defaults used and the file NOT overwritten: {e.Message}"; }
                if (readOk)
                {
                    // writes the file with every field once (fields added by newer versions included); later switching does not write it
                    try { ConfigManager.SaveConfig<Config>(this); }
                    catch (Exception e) { cfgNote = $"could not write SteamAutoPress.json, the values read are used: {e.Message}"; }
                }
                // out of the loader's cache, so its unload save (Name and Version only) cannot rewrite the file
                try
                {
                    var f = typeof(ConfigManager).GetField("Configs", BindingFlags.NonPublic | BindingFlags.Static);
                    if (f?.GetValue(null) is IDictionary d) { var k = Author + ":" + Name; if (d.Contains(k)) d.Remove(k); }
                }
                catch { }
                if (_config.WriteLog) OpenLog();
                if (cfgNote != null) { Log.Warn("[SteamAutoPress] " + cfgNote); Write(cfgNote); }
                _toggle = HotKey.Parse(_config.ToggleKey);
                CheckGame();
                InstallQuietHook();
                if (_config.Enabled && !_ready)
                {
                    _config.Enabled = false;
                    Write($"Enabled is true in SteamAutoPress.json, but the start checks failed ({_notReady}): off");
                }
                _lastEnabled = _config.Enabled;
                if (_config.Enabled) ResetRun();
                var msg = $"loaded {Ver}: enabled={_config.Enabled}, toggle key={_config.ToggleKey} ({_toggle}), solo only={_config.SoloOnly}, " +
                          $"skip results={_config.SkipResults}, auto restart={_config.AutoRestart}, " +
                          $"show status={_config.ShowStatus}, language={_config.Language}, exe=0x{_exe:X}, " +
                          $"{(_ready ? "key sites as expected: may write" : "NOT usable: " + _notReady)}, " +
                          $"restart {(_restartOk ? "usable" : "NOT usable: " + _restartNote)}, " +
                          $"jackpot movie skip {(_skipOk ? "usable" : "NOT usable: " + _skipNote)}, " +
                          $"reward tables {(_tablesOk ? "readable" : "NOT used (" + _tablesNote + "): the item log check counts 2 x mult + 8 new jackpot ids")}, " +
                          $"jackpot forecast {(_gaugeOk ? "usable" : "NOT used (" + _gaugeNote + "): the item log check counts the jackpot ids for every round")}, " +
                          $"reward table choice {(_seasonOk ? "usable" : "NOT used (" + _seasonNote + "): the item log check counts the six tables together")}, " +
                          $"fuel cost {(_costOk ? $"as exe+0x{RvaCost:X} (10 x {{{_mult0}, {_mult1}}}, the table read each time)" : "NOT readable: AutoRestart is not usable")}, " +
                          $"FuelMultiplier {_config.FuelMultiplier} {(_multOk ? "usable (with the game's x10 fuel choice, while on)" : "NOT usable: " + _multNote)}, " +
                          $"quiet rank-6 draws: {_quietNote}, " +
                          $"fast mode: {FastText()}, log={_logPath ?? "off"}";
                Log.Info("[SteamAutoPress] " + msg);
                Write(msg);
            }
            catch (Exception e)
            {
                _ready = _restartOk = _skipOk = false;
                _waitsOk = _jackpotOk = _resultOk = _eventsOk = _queueOk = _popupOk = _holdOk = _fastPopupsOk = _talkOk = false;
                if (_config != null) _config.Enabled = false;
                Log.Error($"[SteamAutoPress] load error, plugin stays off: {e}");
                Write($"load error, plugin stays off: {e}");
            }
        }

        private void CheckGame()
        {
            try { _exe = Process.GetCurrentProcess().MainModule?.BaseAddress.ToInt64() ?? 0; } catch { _exe = 0; }
            CheckImage();
        }

        // every start check, against the image at _exe
        private void CheckImage()
        {
            _ready = _costOk = _restartOk = _skipOk = _tablesOk = _gaugeOk = _seasonOk = false;
            _waitsOk = _jackpotOk = _resultOk = _eventsOk = _queueOk = _popupOk = _holdOk = _fastPopupsOk = _talkOk = false;
            _imageSize = 0;
            uint stamp = 0;
            if (_exe != 0 && TryRead(_exe + 0x3C, out int lfanew) && lfanew > 0 && lfanew < 0x1000 && TryRead(_exe + lfanew + 8, out uint ts))
            {
                stamp = ts;
                if (TryRead(_exe + lfanew + 24 + 56, out uint size)) _imageSize = size;   // SizeOfImage
            }
            if (stamp != Build421810) { _notReady = $"exe timestamp 0x{stamp:X8} is not build 421810"; Write(_notReady); return; }
            var bad = CheckSites(Sites);
            if (bad != null) { _notReady = bad; Write(_notReady); return; }
            if (Rel(_exe + 0xF9826D, 7) != _exe + RvaFacility) { _notReady = $"the sFacility store does not point to exe+0x{RvaFacility:X}"; Write(_notReady); return; }
            if (Rel(_exe + 0x6666DE, 7) != _exe + RvaUserData || Rel(_exe + 0x6666E5, 5) != _exe + RvaGetSlot)
            { _notReady = "StartRound does not read the save slot as expected"; Write(_notReady); return; }
            if (!JumpTableIs(8, RvaState8)) { _notReady = $"the state table entry of state 8 is not 0x{RvaState8:X}"; Write(_notReady); return; }
            _ready = true;
            _notReady = null;

            // the fuel cost (10 x table[mult < 2 ? mult : 0]); without it AutoRestart is not usable (the rounds are only logged)
            bool costFn = Matches(_exe + RvaCost, CostPat)
                          && Rel(_exe + RvaCost + 4, 7) == _exe + RvaUserData
                          && Rel(_exe + RvaCost + 11, 5) == _exe + RvaGetSlot
                          && Rel(_exe + RvaCost + 31, 7) == _exe + RvaFuelTable
                          && Matches(_exe + 0x666711, "E8 ?? ?? ?? ??") && Rel(_exe + 0x666711, 5) == _exe + RvaCost;
            // 1.2.0: {1, 2..1000} is taken as left by an earlier load of this plugin (FuelMultiplier): the game's 10 is kept as
            // the base and the entry is set back when allowed (MultTick / RestoreMult)
            _multOk = false;
            _multWritten = 0;
            if (costFn && TryRead(_exe + RvaFuelTable, out uint m0) && TryRead(_exe + RvaFuelTable + 4, out uint m1)
                && m0 >= 1 && m0 <= 1000 && m1 >= 1 && m1 <= 1000)
            {
                _costOk = true;
                if (m0 == 1 && m1 != GameMult) { _mult0 = 1; _mult1 = GameMult; }
                else { _mult0 = m0; _mult1 = m1; }
                if (m0 != 1 || m1 != 10) Write($"note: the fuel multipliers are {{{m0}, {m1}}}, not {{1, 10}}");
                _multLive = (int)m1;
                string multBad = null;
                foreach (var r in MultReaders)
                    if (!Matches(_exe + r, "48 8D ?? ?? ?? ?? ??") || Rel(_exe + r, 7) != _exe + RvaFuelTable) { multBad = $"the table read at exe+0x{r:X} is not as expected"; break; }
                if (multBad == null && Rel(_exe + RvaHasFuel + 0x25, 7) != _exe + RvaFuelTable) multBad = "the fuel check does not read the table";
                if (multBad == null && m0 != 1) multBad = $"the table is {{{m0}, {m1}}} (another mod?)";
                if (multBad == null)
                {
                    _multOk = true;
                    _multNote = null;
                    if (m1 != GameMult)
                    {
                        _multWritten = (int)m1;   // set back to 10 by MultTick / RestoreMult when allowed
                        Write($"FuelMultiplier: the table is {{1, {m1}}} at load, left by an earlier load of this plugin (the game never writes it): set back to {GameMult} when allowed");
                    }
                }
                else { _multNote = multBad; Write("FuelMultiplier not usable: " + multBad); }
            }
            else Write($"the fuel cost function exe+0x{RvaCost:X} or its table is not as expected: AutoRestart is not usable");

            // AutoRestart: the same calls and writes as the start key in state 5
            _restartNote = CheckSites(RestartSites);
            if (_restartNote == null)
            {
                if (!JumpTableIs(4, RvaState4) || !JumpTableIs(5, RvaState5)) _restartNote = "the state table entries of states 4 / 5 are not as expected";
                else if (Rel(_exe + RvaStartSite, 7) != _exe + RvaStartName || Rel(_exe + RvaStartSite + 10, 5) != _exe + RvaSound
                         || Rel(_exe + RvaStartSite + 18, 5) != _exe + RvaStartFn || Rel(_exe + 0x6671ED, 5) != _exe + RvaHasFuel)
                    _restartNote = "the start code of state 5 does not call the expected functions";
                else if (Rel(_exe + RvaHasFuel + 0x0A, 7) != _exe + RvaUserData || Rel(_exe + RvaHasFuel + 0x25, 7) != _exe + RvaFuelTable)
                    _restartNote = "the fuel check does not read the expected save slot and table";
                else if (!_costOk) _restartNote = "the fuel cost is not known";
            }
            if (_restartNote == null)
            {
                _fnSound = (delegate* unmanaged<nint, nint, void>)(void*)(_exe + RvaSound);
                _fnStart = (delegate* unmanaged<nint, void>)(void*)(_exe + RvaStartFn);
                _restartOk = true;
            }
            else Write("AutoRestart not usable: " + _restartNote);

            // SkipResults: the same two steps as the skip key in the jackpot movie
            _skipNote = CheckSites(SkipSites);
            if (_skipNote == null)
            {
                long m = _exe + RvaMovieUpdate;
                if (!JumpTableIs(12, RvaState12) || Rel(_exe + RvaState12 + 3, 5) != _exe + RvaJackpot)
                    _skipNote = "state 12 does not call the jackpot code";
                else if (Rel(_exe + 0x668511, 7) != _exe + RvaStage || Rel(_exe + 0x668518, 5) != _exe + RvaMovieStart
                         || Rel(_exe + 0x66827B, 7) != _exe + RvaStage || Rel(_exe + 0x668282, 5) != _exe + RvaMovieRunning)
                    _skipNote = "the jackpot does not use the stage object's movie as expected";
                else if (Rel(_exe + 0x1A8463B, 5) != m || !TryRead(_exe + RvaStageVtbl + 6 * 8, out long slot6) || slot6 != _exe + RvaStageMove)
                    _skipNote = "the stage object's update does not run the movie update";
                else if (Rel(m + 0xE1, 5) != _exe + RvaFrames || Rel(m + 0xEE, 5) != _exe + RvaSkipKey || Rel(m + 0x121, 7) != _exe + RvaMhGui
                         || Rel(m + 0x141, 7) != _exe + RvaFadeOwner || Rel(m + 0x14B, 8) != _exe + RvaFadeSeconds || Rel(m + 0x157, 5) != _exe + RvaFadeOut)
                    _skipNote = "the skip code of the movie does not use the expected objects and functions";
                else if (Rel(_exe + RvaMovieStart, 7) != _exe + 0x51C42B8 || Rel(_exe + RvaMovieStart + 0x20, 7) != _exe + RvaFadeOwner)
                    _skipNote = "the movie start is not as expected";
                else if (!TryRead(_exe + RvaFadeSeconds, out float fs) || !(fs > 0f && fs < 2f))
                    _skipNote = "the fade time is not a small positive number";
            }
            if (_skipNote == null)
            {
                _fnFadeOut = (delegate* unmanaged<nint, float, int, void>)(void*)(_exe + RvaFadeOut);
                _fnFrames = (delegate* unmanaged<nint, int>)(void*)(_exe + RvaFrames);
                _skipOk = true;
            }
            else Write("SkipResults not usable: " + _skipNote);

            // the reward tables for the item log check (without them: 2 x mult + 8 new jackpot ids are assumed)
            _tablesNote = CheckSites(TableSites);
            if (_tablesNote == null)
            {
                long t = _exe + 0x5C9A20;
                if (Rel(t + 0x0C, 7) != _exe + RvaTables + 0x08 || Rel(t + 0x1A, 7) != _exe + RvaTables + 0x10 || Rel(t + 0x28, 7) != _exe + RvaTables + 0x18
                    || Rel(t + 0x36, 7) != _exe + RvaTables + 0x20 || Rel(t + 0x3F, 7) != _exe + RvaTables || Rel(t + 0x49, 8) != _exe + RvaTables + 0x28
                    || Rel(t + 0x53, 5) != _exe + 0x462700 || Rel(_exe + 0x668527, 5) != _exe + RvaJackpotMult || Rel(_exe + RvaJackpotMult + 0x1F, 7) != _exe + RvaFuelTable)
                    _tablesNote = "the reward tables are not read as expected";
            }
            if (_tablesNote == null) _tablesOk = true;
            else Write("reward tables not used: " + _tablesNote);

            // the jackpot forecast for the item log check (without it: the jackpot ids are counted for every round)
            _gaugeNote = CheckSites(GaugeSites);
            if (_gaugeNote == null)
            {
                long p = _exe + RvaPayoutGain, th = _exe + RvaThreshold, ag = _exe + RvaAddGauge;
                if (Rel(_exe + 0x66594E + 0x0B, 7) != _exe + RvaUserData || Rel(_exe + 0x66594E + 0x12, 5) != _exe + RvaGetSlot
                    || Rel(p + 0x21, 7) != _exe + RvaUserData || Rel(p + 0x28, 5) != _exe + RvaGetSlot || Rel(p + 0x35, 7) != _exe + RvaUserData
                    || Rel(p + 0x43, 5) != _exe + RvaGain || Rel(p + 0x4D, 5) != _exe + RvaGetSlot || Rel(p + 0x57, 5) != _exe + RvaAddGauge
                    || Rel(p + 0x73, 7) != _exe + RvaUserData || Rel(p + 0x7C, 5) != _exe + RvaGetSlot || Rel(p + 0x88, 5) != _exe + RvaThreshold)
                    _gaugeNote = "the payout does not add the gain and check the jackpot as expected";
                else if (Rel(th + 0x04, 7) != _exe + RvaUserData || Rel(th + 0x0B, 5) != _exe + RvaGetSlot
                         || Rel(th + 0x25, 7) != _exe + RvaUserData || Rel(th + 0x2C, 5) != _exe + RvaGetSlot)
                    _gaugeNote = "the threshold does not read the save slot as expected";
                else if (Rel(_exe + RvaGain + 0x18, 7) != _exe + RvaGainTable || Rel(_exe + RvaGain + 0x1F, 5) != _exe + RvaTableRow)
                    _gaugeNote = "the gain does not read the expected table";
                else if (Rel(ag + 0x3F, 5) != _exe + RvaThreshold || Rel(ag + 0x58, 5) != _exe + RvaThreshold)
                    _gaugeNote = "AddGauge does not cap the gauge at the threshold as expected";
            }
            if (_gaugeNote == null) _gaugeOk = true;
            else Write("jackpot forecast not used: " + _gaugeNote);

            // the reward table the jackpot draws from (without it: the six tables are counted together)
            _seasonNote = !_tablesOk ? "the reward tables are not used" : CheckSites(SeasonSites);
            if (_seasonNote == null)
            {
                long j = _exe + 0x6681EB, a = _exe + RvaActiveTable;
                if (Rel(j, 5) != _exe + RvaJackpotMult || Rel(j + 0x39, 5) != _exe + RvaDrawLane || Rel(j + 0x63, 5) != _exe + RvaDrawLane
                    || Rel(j + 0x72, 5) != _exe + RvaLogAdd)
                    _seasonNote = "the jackpot does not draw through DrawLane into the item log as expected";
                else if (Rel(_exe + 0x5C9A0A, 5) != a || Rel(a + 0x06, 5) != _exe + RvaSeason
                         || Rel(a + 0x12, 7) != _exe + RvaTables + 0x08 || Rel(a + 0x23, 7) != _exe + RvaTables + 0x10 || Rel(a + 0x34, 7) != _exe + RvaTables + 0x18
                         || Rel(a + 0x45, 7) != _exe + RvaTables + 0x20 || Rel(a + 0x51, 7) != _exe + RvaTables || Rel(a + 0x5B, 8) != _exe + RvaTables + 0x28)
                    _seasonNote = "DrawLane does not pick its table as expected";
                else if (Rel(_exe + RvaSeason, 5) != _exe + RvaSeasonBody || Rel(_exe + RvaSeasonBody, 7) != _exe + RvaNet)
                    _seasonNote = "the season index is not read as expected";
            }
            if (_seasonNote == null) _seasonOk = true;
            else Write("reward table choice not used: " + _seasonNote);

            CheckFast();
        }

        // fast mode: the start check of each part; a part that fails is not used (pressing still works)
        private void CheckFast()
        {
            // the GUI event queue check (needed by FastWaits, FastJackpot's game waits and FastResult): the payout and the
            // jackpot draws add their events to [sMhGUI] + 0x4F60 through the function that adds an event
            _queueNote = CheckSites(QueueSites);
            if (_queueNote == null && (Rel(_exe + 0x665B93, 7) != _exe + RvaMhGui || Rel(_exe + 0x665C2F, 5) != _exe + RvaGuiPush
                                       || Rel(_exe + 0x6682AD, 7) != _exe + RvaMhGui || Rel(_exe + 0x668355, 5) != _exe + RvaGuiPush))
                _queueNote = "the payout or the jackpot draw does not add its GUI event to sMhGUI's queue as expected";
            if (_queueNote == null) _queueOk = true;
            else Write("GUI event queue check not usable (FastWaits, FastJackpot's game waits and FastResult are not used): " + _queueNote);

            // 1.1.1, the reward pop-up list: the Steamworks screen as the game builds it, finds it and sends it the rewards and
            // the start; without it FastWaits and the short jackpot draw wait are not used
            _popupNote = CheckSites(PopupSites);
            if (_popupNote == null)
            {
                if (Rel(_exe + 0xAD2A54, 7) != _exe + RvaGuiSteamVtbl || Rel(_exe + 0xAD2C61, 5) != _exe + RvaStatusCtor
                    || Rel(_exe + RvaStatusCtor + 0x21, 7) != _exe + RvaStatusVtbl)
                    _popupNote = "the Steamworks screen's constructor does not build the screen and its status panel as expected";
                else if (!TryRead(_exe + RvaGuiSteamVtbl + 74 * 8, out long vOpen) || vOpen != _exe + RvaScreenOpen
                         || !TryRead(_exe + RvaGuiSteamVtbl + 76 * 8, out long vUpd) || vUpd != _exe + RvaScreenUpdate
                         || Rel(_exe + 0xAD4387, 5) != _exe + RvaPopupUpdate)
                    _popupNote = "the Steamworks screen's vtable does not open and update the screen as expected";
                else if (Rel(_exe + RvaScreenOpen + 0x17, 7) != _exe + RvaFacility || Rel(_exe + 0xAD3B89, 5) != _exe + RvaStatusSetup
                         || Rel(_exe + RvaStartHandler + 0x51, 5) != _exe + RvaStatusHide)
                    _popupNote = "the screen does not set up and hide its status panel as expected";
                else if (Rel(_exe + 0x66632D, 7) != _exe + RvaMhGui || Rel(_exe + 0x6663A4, 6) != Rel(_exe + RvaGuiFind + 0x37, 6)
                         || Rel(_exe + 0x6663CB, 7) != _exe + RvaRewardEvent || !TryRead(_exe + RvaRewardEvent + 0x10, out long vReward)
                         || vReward != _exe + RvaRewardCall || Rel(_exe + RvaRewardCall + 0x0F, 5) != _exe + RvaPopupAdd)
                    _popupNote = "GiveReward does not send its reward to the screen's list as expected";
                else if (Rel(_exe + 0x6661A9, 5) != _exe + RvaLogAdd || !Matches(_exe + 0x66825D, "E8 ?? ?? ?? ??") || Rel(_exe + 0x66825D, 5) != _exe + RvaLogAdd)
                    _popupNote = "the payout or the jackpot draw does not call GiveReward as expected";
                else if (Rel(_exe + 0x668922, 5) != _exe + RvaGuiFind || Rel(_exe + 0x668937, 7) != _exe + RvaStartEvent
                         || !TryRead(_exe + RvaStartEvent + 0x10, out long vStart) || vStart != _exe + RvaStartCall
                         || Rel(_exe + RvaStartCall + 6, 6) != _exe + RvaStartHandler)
                    _popupNote = "the start event does not reach the screen's start handler as expected";
                else if (!(_imageSize > 0x1000 && _imageSize < 0x10000000)) _popupNote = $"the size of the game's image (0x{_imageSize:X}) is not known";
            }
            if (_popupNote == null) _popupOk = true;
            else Write("reward pop-up list check not usable (FastWaits and the short jackpot draw wait are not used): " + _popupNote);

            // FastJackpot: the 1 s of state 11 and the jackpot draw wait (the plugin's own two waits need no game check)
            _jackpotNote = CheckSites(JackpotSites);
            if (_jackpotNote == null)
            {
                if (!JumpTableIs(10, RvaState10) || !JumpTableIs(11, RvaState11) || !JumpTableIs(12, RvaState12))
                    _jackpotNote = "the state table entries of states 10 / 11 / 12 are not as expected";
                else if (Rel(_exe + RvaState12 + 3, 5) != _exe + RvaJackpot) _jackpotNote = "state 12 does not call the jackpot code";
                else if (Rel(_exe + RvaState11, 7) != _exe + RvaMain || Rel(_exe + RvaDrawWait, 7) != _exe + RvaMain)
                    _jackpotNote = "state 11 or the jackpot draw wait is not counted down with the frame time";
                else if (!_queueOk) _jackpotNote = "the GUI event queue check is not usable";
            }
            if (_jackpotNote == null) _jackpotOk = true;
            else Write("FastJackpot: the game's 1 s wait and the jackpot draw wait are not usable (the plugin's own waits still are): " + _jackpotNote);

            // 1.1.1: the jackpot hold (the next draw waits while too many rewards wait for a pop-up) uses the pop-up list and
            // the draw wait that FastJackpot's check covers
            _holdOk = _popupOk && _jackpotOk;
            if (!_holdOk) Write("jackpot hold not usable (FastWaits is not used): " + (!_popupOk ? "the reward pop-up list check is not usable" : "FastJackpot's check of the draw wait failed"));

            // FastWaits: the constructor of cSteamControl (the class whose vtable Tick checks) writes the six waits, and the
            // game reads them only to copy them into the lock. 1.1.1: it also needs the jackpot hold (and so the pop-up list).
            _waitsNote = CheckSites(WaitSites);
            if (_waitsNote == null && Rel(_exe + 0x66400D, 7) != _exe + RvaSteamVtbl) _waitsNote = "the constructor does not write the cSteamControl vtable";
            if (_waitsNote == null && Rel(_exe + 0x666C64 + 0x1B, 7) != _exe + RvaMain) _waitsNote = "the lock is not counted down with the frame time";
            if (_waitsNote == null && !_queueOk) _waitsNote = "the GUI event queue check is not usable";
            if (_waitsNote == null && !_popupOk) _waitsNote = "the reward pop-up list check is not usable";
            if (_waitsNote == null && !_holdOk) _waitsNote = "the jackpot hold is not usable (FastJackpot's check of the draw wait failed)";
            if (_waitsNote == null) _waitsOk = true;
            else Write("FastWaits not usable: " + _waitsNote);

            // FastResult: the three lane animations the result waits for
            _resultNote = CheckSites(ResultSites);
            if (_resultNote == null)
            {
                if (!JumpTableIs(10, RvaState10)) _resultNote = "the state table entry of state 10 is not as expected";
                else if (Rel(_exe + RvaState10 + 0x34, 5) != _exe + RvaLaneDone) _resultNote = "the result does not check the lane animations";
                else if (!TryRead(Rel(_exe + RvaLaneDone + 0x16, 7), out float one) || one != 1f) _resultNote = "the done check does not compare with 1.0";
                else if (Rel(_exe + RvaLaneNew + 0x2A, 7) != _exe + RvaLaneVtbl || Rel(_exe + 0x664121 + 0x12, 5) != _exe + RvaLaneNew)
                    _resultNote = "the constructor does not build the lanes with the lane animation vtable";
                else if (Rel(_exe + 0x665DEA + 0x0A, 5) != _exe + RvaLaneRestart) _resultNote = "the payout does not restart the lanes as expected";
                else if (!TryRead(_exe + RvaLaneVtbl + 0x28, out long vStart) || vStart != _exe + RvaLaneStart
                         || !TryRead(_exe + RvaLaneVtbl + 0x30, out long vUpdate) || vUpdate != _exe + RvaLaneUpdate)
                    _resultNote = "the lane animation vtable is not as expected";
                else if (Rel(_exe + RvaLaneStart + 0x17, 5) != _exe + RvaAnimStart || Rel(_exe + RvaLaneUpdate + 9, 5) != _exe + RvaLaneStep
                         || Rel(_exe + RvaLaneStep + 0x0F, 7) != _exe + RvaMain)
                    _resultNote = "the lane animation does not start or step as expected";
                else if (!_queueOk) _resultNote = "the GUI event queue check is not usable";
            }
            if (_resultNote == null) _resultOk = true;
            else Write("FastResult not usable: " + _resultNote);

            // FastEvents: state 4, the event phases and the function that ends an event
            _eventsNote = CheckSites(EventSites);
            if (_eventsNote == null && !JumpTableIs(4, RvaState4)) _eventsNote = "the state table entry of state 4 is not as expected";
            if (_eventsNote == null) _eventsOk = true;
            else Write("FastEvents not usable: " + _eventsNote);

            // 1.1.2, FastPopups: the pop-ups as the screen's constructor builds them, the reads of their shown time when a
            // pop-up is placed, the countdown, the fade end and the halving; it needs the reward pop-up list check (the screen
            // is found by it)
            _fastPopupsNote = !_popupOk ? "the reward pop-up list check is not usable" : CheckSites(FastPopupSites);
            if (_fastPopupsNote == null)
            {
                if (Rel(_exe + 0xAD2B2F, 7) != _exe + RvaPopupVtbl || Rel(_exe + 0xAD2B3D, 7) != _exe + RvaTweenVtbl || Rel(_exe + 0xAD2B44, 7) != _exe + RvaTweenEase)
                    _fastPopupsNote = "the screen's constructor does not build the pop-ups as expected";
                else if (Rel(_exe + 0xAD43E5, 7) != _exe + RvaFadeEndVtbl || !TryRead(_exe + RvaFadeEndVtbl + 0x10, out long vFade) || vFade != _exe + RvaFadeEndCall)
                    _fastPopupsNote = "the pop-up's fade does not end as expected";
                else if (!TryRead(Rel(_exe + 0xAD4AC3, 8), out float half) || half != 0.5f)
                    _fastPopupsNote = "placing a pop-up does not halve the longer ones";
            }
            if (_fastPopupsNote == null) _fastPopupsOk = true;
            else Write("FastPopups not usable: " + _fastPopupsNote);

            // 1.1.2, FastTalk: the bonus-time changes ask for the hunter's facility action, the camera check reads the master
            // hunter's camera, the GUI suppression reads the expected objects and the screen's update runs it, the focus
            // gives the input through the accept check
            _talkNote = CheckSites(TalkSites);
            if (_talkNote == null)
            {
                long sup = _exe + RvaSuppress;
                if (Rel(_exe + 0x668DCC, 7) != _exe + RvaPlayerMgr || Rel(_exe + 0x668DDC, 5) != _exe + RvaPlayerRequest
                    || Rel(_exe + 0x668E4F, 7) != _exe + RvaPlayerMgr || Rel(_exe + 0x668E5F, 5) != _exe + RvaPlayerRequest)
                    _talkNote = "the bonus-time changes do not ask sPlayer for the facility action as expected";
                else if (Rel(_exe + RvaCamBusy + 4, 7) != _exe + RvaPlayerMgr || Rel(_exe + RvaCamBusy + 0xB, 5) != _exe + RvaMasterHunter
                         || Rel(_exe + RvaCamBusy + 0x25, 5) != _exe + RvaCamBusyCtl)
                    _talkNote = "the camera check does not read the master hunter's camera as expected";
                else if (Rel(sup + 0x34, 5) != _exe + RvaCamBusy || Rel(sup + 0x39, 7) != _exe + RvaStage || Rel(sup + 0x49, 7) != _exe + RvaMhGui
                         || Rel(sup + 0x5C, 7) != _exe + RvaNpcMgr || Rel(sup + 0x63, 5) != _exe + RvaNpcBusy
                         || Rel(sup + 0x72, 5) != _exe + 0x1A83B70 || Rel(sup + 0x82, 5) != _exe + 0x1A83AD0 || Rel(sup + 0x92, 5) != _exe + 0x1A83B60
                         || Rel(sup + 0xA2, 5) != _exe + 0x1A83AC0 || Rel(sup + 0xB2, 5) != _exe + 0x1A83B80 || Rel(sup + 0xD5, 7) != _exe + RvaMhGui
                         || Rel(sup + 0x114, 7) != _exe + RvaGameState || Rel(sup + 0x13A, 7) != _exe + RvaMhGui || Rel(sup + 0x157, 7) != _exe + RvaMhGui
                         || Rel(sup + 0x165, 5) != _exe + RvaHideMask || Rel(sup + 0x188, 7) != _exe + RvaStage || Rel(sup + 0x18F, 5) != _exe + 0x1A83AD0
                         || Rel(sup + 0x1F6, 7) != _exe + RvaStage || Rel(sup + 0x1FD, 5) != _exe + RvaMovieRunning)
                    _talkNote = "the GUI suppression does not read the expected objects";
                else if (Rel(_exe + 0x1FB6B9E, 5) != sup || !TryRead(_exe + RvaGuiSteamVtbl + 9 * 8, out long vBase) || vBase != _exe + RvaGuiBaseUpdate
                         || !TryRead(_exe + RvaGuiSteamVtbl + 76 * 8, out long vUpd) || vUpd != _exe + RvaScreenUpdate)
                    _talkNote = "the Steamworks screen's update does not run the GUI suppression as expected";
                else if (Rel(_exe + 0x1AEAB55, 5) != _exe + RvaGuiAccepts) _talkNote = "the focus does not give the input through the accept check";
                else if (Rel(_exe + 0x667441, 5) != _exe + 0x1FB68A0 || !JumpTableIs(8, RvaState8)) _talkNote = "state 8 is not as expected";
                else if (!_popupOk) _talkNote = "the reward pop-up list check is not usable";
            }
            if (_talkNote == null) _talkOk = true;
            else Write("FastTalk not usable: " + _talkNote);
        }

        // the fast mode settings and whether each part can be used (for the log)
        private string FastText()
        {
            var c = _config;
            if (c == null) return "?";
            static string Part(bool on, bool ok, string note) => !on ? "off" : ok ? "on" : $"on but NOT usable ({note})";
            string jp = !c.FastJackpot ? "off"
                      : !_jackpotOk ? $"on, the plugin's own waits only ({_jackpotNote})"
                      : !_popupOk ? "on, without the short draw wait (the reward pop-up list check is not usable)"
                      : "on";
            return $"FastWaits {Part(c.FastWaits, _waitsOk, _waitsNote)} ({c.FastWaitSeconds:0.###} s), " +
                   $"FastJackpot {jp} (draw wait {c.FastDrawSeconds:0.###} s), " +
                   $"FastResult {Part(c.FastResult, _resultOk, _resultNote)}, FastEvents {Part(c.FastEvents, _eventsOk, _eventsNote)}, " +
                   $"FastPopups {Part(c.FastPopups, _fastPopupsOk, _fastPopupsNote)} ({c.PopupSeconds:0.###} / {c.PopupSeconds * 0.5f:0.###} s" +
                   $"{(c.FastPopups && _fastPopupsOk && !(c.FastWaits && _waitsOk) && !(c.FastJackpot && _jackpotOk) ? "; used only with FastWaits or FastJackpot" : "")}), " +
                   $"FastTalk {Part(c.FastTalk, _talkOk, _talkNote)}, EvenRounds {(!c.EvenRounds ? "off" : c.FastWaits && _waitsOk ? "on" : "on, used only with FastWaits")}, " +
                   $"GUI event queue check {(_queueOk ? $"usable (waits above {GuiQueueLimit} of {GuiQueueSize})" : "NOT usable: " + _queueNote)}, " +
                   $"reward pop-up list check {PopupText()}";
        }

        private string PopupText()
        {
            var c = _config;
            if (!_popupOk) return "NOT usable: " + _popupNote;
            string what = _holdOk ? "the key that ends a round and, with FastWaits or FastJackpot, the jackpot's next draw wait" : "the key that ends a round waits";
            return $"usable (RewardPopupLimit {c.RewardPopupLimit}: {what} while more than {c.RewardPopupLimit} rewards wait for a pop-up; " +
                   $"stops above {PopupStopAt}, or when the screen's data is not as the game writes it)";
        }

        public void OnUnload()
        {
            try
            {
                _quietOn = false;
                try { _quietHook?.Disable(); } catch { }
                try { int q = System.Threading.Interlocked.Exchange(ref _quietSkipped, 0); if (q > 0) Write($"QUIET: {q} pop-ups of rank-6 draws left out in a jackpot not seen to its end"); } catch { }
                try { RestoreMult("the plugin is unloaded", true); } catch { }
                try { RestoreWaits("the plugin is unloaded"); } catch { }
                try { RestorePopups("the plugin is unloaded", true); } catch { }
                try { Write($"unload. this session: {_totRounds} rounds pressed, {_totPresses} presses written, {_totPerfect} rounds with 3 hits, {_totSkips} jackpot movies skipped, {_totRestarts} restarts, {FastCountText(_tot)}"); } catch { }
                _overlay = null;
                lock (_logLock)
                {
                    try { _w?.Dispose(); } catch { }
                    _w = null;
                }
            }
            catch (Exception e) { try { Log.Error($"[SteamAutoPress] unload error: {e.Message}"); } catch { } }
        }

        // ---------- keys ----------
        [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int vKey);
        [DllImport("user32.dll")] private static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(IntPtr hWnd, out uint processId);

        private static bool GameInFront()
        {
            var w = GetForegroundWindow();
            if (w == IntPtr.Zero) return false;
            GetWindowThreadProcessId(w, out var pid);
            return pid == (uint)Environment.ProcessId;
        }

        private static bool Down(int vk) => (GetAsyncKeyState(vk) & 0x8000) != 0;

        private struct HotKey
        {
            public int Vk;
            public bool Ctrl, Shift, Alt;

            public static HotKey Parse(string s)
            {
                var h = new HotKey();
                var parts = (s ?? "").Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
                if (parts.Length == 0) return h;
                for (int i = 0; i < parts.Length - 1; i++)
                {
                    var m = parts[i].ToLowerInvariant();
                    if (m == "ctrl" || m == "control") h.Ctrl = true;
                    else if (m == "shift") h.Shift = true;
                    else if (m == "alt") h.Alt = true;
                    else return new HotKey();   // unknown modifier: no key
                }
                h.Vk = ParseKey(parts[^1]);
                return h;
            }

            public bool IsDown => Vk != 0 && Down(Vk) && (!Ctrl || Down(0x11)) && (!Shift || Down(0x10)) && (!Alt || Down(0x12));
            public override string ToString() => Vk == 0 ? "no key" : $"{(Ctrl ? "Ctrl+" : "")}{(Shift ? "Shift+" : "")}{(Alt ? "Alt+" : "")}vk 0x{Vk:X}";
        }

        private static int ParseKey(string s)
        {
            s = (s ?? "").Trim();
            var named = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            {
                ["Delete"] = 0x2E, ["Del"] = 0x2E, ["Insert"] = 0x2D, ["Ins"] = 0x2D, ["Home"] = 0x24, ["End"] = 0x23,
                ["PageUp"] = 0x21, ["PageDown"] = 0x22, ["Pause"] = 0x13, ["ScrollLock"] = 0x91, ["PrintScreen"] = 0x2C,
                ["Apps"] = 0x5D, ["Menu"] = 0x5D,
            };
            if (named.TryGetValue(s, out var v)) return v;
            if (s.Length >= 2 && (s[0] == 'F' || s[0] == 'f') && int.TryParse(s.Substring(1), out var f) && f >= 1 && f <= 12) return 0x6F + f;
            if (s.StartsWith("NumPad", StringComparison.OrdinalIgnoreCase) && s.Length == 7 && char.IsDigit(s[6])) return 0x60 + (s[6] - '0');
            if (s.Length == 1 && char.IsLetterOrDigit(s[0]) && s[0] < 128) return char.ToUpperInvariant(s[0]);
            return 0;
        }

        private bool _toggleWas;

        // ---------- switching ----------
        private bool _lastEnabled;
        private const string JaTitle = "蒸気機関を自動で押す";
        private const string EnTitle = "Steamworks Auto Press";

        // on-screen text in the language of the config ("ja" = Japanese, anything else = English)
        private bool IsJa => string.Equals(_config?.Language?.Trim(), "ja", StringComparison.OrdinalIgnoreCase);
        private string T(string ja, string en) => IsJa ? ja : en;

        private void SetEnabled(bool on, string by)
        {
            var c = _config;
            if (c == null || c.Enabled == on) return;
            c.Enabled = on;
            EnabledChanged(on, by);
        }

        private void EnabledChanged(bool on, string by)
        {
            var c = _config;
            _lastEnabled = on;
            if (on && !_ready)
            {
                c.Enabled = false;
                _lastEnabled = false;
                Write($"ON by {by} refused: {_notReady}");
                Flash(T($"{JaTitle}：使えません（ゲームの版か中身が違います。わけは SharpPluginLoader.log に書いてあります）",
                        $"{EnTitle}: cannot be used (this game version is not supported, or the game code differs; see SharpPluginLoader.log)"), 10);
                return;
            }
            if (on)
            {
                ResetRun();
                Write($"ON by {by} (solo only={c.SoloOnly}, " +
                      $"skip results={c.SkipResults}{(c.SkipResults && !_skipOk ? " but not usable" : "")}, " +
                      $"auto restart={c.AutoRestart}{(c.AutoRestart && !_restartOk ? " but not usable" : "")}; fast mode: {FastText()}); presses start at the first key of the next round");
            }
            else
            {
                // the waits FastWaits wrote are set back on the game thread (OnUpdate), in this frame for the key and in the
                // next one for the menu mod
                Write($"OFF by {by}. {RunSummary()}");
                Flash(T($"{JaTitle}：切", $"{EnTitle}: OFF"), 3);
            }
        }

        // ---------- the run (from switching on to the next stop) ----------
        private bool _sawActive;     // a round state (6..12) has been seen since switching on
        private bool _roundOpen;     // inside a round (states 7 / 8), opened at its first key
        private bool _press;         // this plugin presses the open round
        private uint _ourMask;       // keys this plugin pressed in the open round
        private bool _lastRoundOurs; // the last closed round had all three keys pressed by this plugin
        private bool _jackpotAfterOurs;   // state 12 was seen after such a round (cleared by the next round or a restart)
        private int _roundNo;        // rounds seen since load
        private int _payoutRound;    // round closed in state 9 (before the payout): its payout line is written in 10..12
        private uint _lastSt = uint.MaxValue;   // state seen in the last tick of this run
        private uint _fiveFrom = uint.MaxValue; // the state before the current state 5
        private double _fiveSince, _fourSince;  // when the current state 5 / 4 began
        private double _restartAt;              // > 0: a restart was written and state 5 has not been left yet
        private double _lastRestartAt = -100;
        // jackpot movie skip, per jackpot
        private bool _skipDone;
        private int _lastJpStep = -1, _lastMovieStep = -1;
        private double _movieSeenAt, _skipAt;
        private int _logShown = -1;
        // a round counts as pressed when this plugin writes its first press (not when the round opens)
        private int _runRounds, _runPresses, _runPerfect, _runSkips, _runRestarts;
        private int _totRounds, _totPresses, _totPerfect, _totSkips, _totRestarts;
        // timing of the rounds (the log measures the speed): the frame counter of OnUpdate, the last round opened in this
        // run, the first one, and the start of the current block of 100 rounds
        private long _frameNo, _openFrame, _paceFrame;
        private double _openAt, _firstOpenAt, _paceAt;
        private int _openRounds;     // rounds opened in this run (pressed or not)

        // fast mode: how often each part changed a wait (this run / this session)
        private sealed class FastCount { public int Waits, Phase11, Draws, Results, Events, QueueWaits, KeyWaits, Holds, Popups, EvenWaits, TalkKeys, TalkJpWaits; }
        private FastCount _run = new(), _tot = new();
        private static string FastCountText(FastCount f) =>
            $"fast mode: waits written {f.Waits} times, state 11 ended early {f.Phase11} times, jackpot draw waits shortened {f.Draws}, " +
            $"results ended early {f.Results}, events ended early {f.Events}; frames waited for the GUI event queue {f.QueueWaits}; " +
            $"frames the key that ends a round waited for the reward pop-ups {f.KeyWaits}, frames a jackpot draw was held {f.Holds}; " +
            $"pop-up times written {f.Popups} times, frames the key that ends a round waited to spread the rounds out {f.EvenWaits}, " +
            $"keys written during the camera after a bonus-time change {f.TalkKeys}, " +
            $"rounds whose key that ends the round waited for that camera because they could reach a jackpot {f.TalkJpWaits}";
        // per jackpot: the draw waits shortened in it, the frames its next draw was held and since when (0: not held);
        // per run: one line for a part that was skipped for a reason
        private int _jpDraws, _jpHolds;
        private double _holdSince;
        private readonly HashSet<string> _fastNoted = new();
        // the most events seen in the GUI event queue (at the plugin's update) since the last PACE line, and in this jackpot
        private long _queueMaxPace = -1, _queueMaxJp = -1;
        // 1.1.1, the reward pop-ups, read every frame in the states 4..12 (PopupTick): the Steamworks screen found this frame
        // (0: none), whether its list was read and passed the checks, its status panel is set up, the number of rewards waiting
        // for a pop-up, and why it was not read; the screen object whose data was once found not as the game writes it, and
        // what was found (kept across runs: that object is not used again); the most seen since the last PACE line and in
        // this jackpot; the screen object whose line was written in this run
        private long _screen;
        private bool _popupReadable, _screenSetUp;
        private long _popupCount = -1;
        private string _popupWhy;
        private long _damagedScreen;
        private string _damageWhy;
        private long _popupMaxPace = -1, _popupMaxJp = -1;
        private long _screenLogged;
        // FindScreen: sMhGUI's GUI list as read, and where the screen was found last time (its place and the object)
        private byte[] _guiList = Array.Empty<byte>();
        private int _screenIdx = -1, _findCount;
        private long _screenAt;

        private sealed class Pending
        {
            public int Round, Step, Key;
            public double At;
        }
        private Pending _pending;

        private void ResetRun()
        {
            _sawActive = false;
            _roundOpen = false;
            _press = false;
            _ourMask = 0;
            _lastRoundOurs = false;
            _jackpotAfterOurs = false;
            _pending = null;
            _payoutRound = 0;
            _lastSt = uint.MaxValue;
            _fiveFrom = uint.MaxValue;
            _restartAt = 0;
            _lastRestartAt = -100;
            _skipDone = false;
            _lastJpStep = _lastMovieStep = -1;
            _logShown = -1;
            _runRounds = _runPresses = _runPerfect = _runSkips = _runRestarts = 0;
            _openAt = _firstOpenAt = _paceAt = 0;
            _openFrame = _paceFrame = 0;
            _openRounds = 0;
            _run = new FastCount();
            _jpDraws = _jpHolds = 0;
            _holdSince = 0;
            _queueMaxPace = _queueMaxJp = -1;
            _popupMaxPace = _popupMaxJp = -1;
            _screenLogged = 0;
            _fwSoloAt = -100;
            _fwSoloWhy = null;
            // 1.1.2
            _fpSoloAt = -100;
            _fpSoloWhy = null;
            _evenTokens = 2;
            _evenAt = 0;
            _bonusStartAt = -1;
            _lastEvent4 = 0;
            _guiShutSince = -1;
            _talkKeysInShut = 0;
            _roundJp = null;
            _roundJpNote = null;
            _talkJpRound = -1;
            lock (_fastNoted) _fastNoted.Clear();
        }

        private string RunSummary()
        {
            string pace = "";
            if (_openRounds >= 2 && _openAt > _firstOpenAt)
            {
                double s = _openAt - _firstOpenAt;
                pace = $"; {_openRounds - 1} round starts in {s:0.0} s ({(_openRounds - 1) / s * 60:0.0} per minute)";
            }
            return $"this run: {_runRounds} rounds pressed, {_runPresses} presses written, {_runPerfect} rounds with 3 hits, {_runSkips} jackpot movies skipped, " +
                   $"{_runRestarts} restarts{pace}; {FastCountText(_run)}";
        }

        // one log line per run for a fast mode part skipped for a reason (the reason without numbers is the key)
        private void FastNote(string key, string s)
        {
            bool add;
            lock (_fastNoted) add = _fastNoted.Count < 200 && _fastNoted.Add(key);
            if (add) Write(s);
        }

        // why: the log line (English); msg: the on-screen reason, already in the language of the config (T(ja, en))
        private void Stop(string why, string msg, double seconds = 10)
        {
            if (_config == null) return;
            bool was = _config.Enabled;
            _config.Enabled = false;
            _lastEnabled = false;
            _press = false;
            if (!was) { RestoreWaits("stopped: " + why); RestorePopups("stopped: " + why); return; }
            Write($"STOP (off until switched on again): {why}. {RunSummary()}" +
                  (_pending != null ? $"; the last press (round {_pending.Round} step {_pending.Step} key {_pending.Key}) is still in the buffer: it is the right key and the game takes it at its next input pass" : ""));
            _pending = null;
            _restartAt = 0;
            RestoreWaits("stopped");
            RestorePopups("stopped");
            Flash(T($"{JaTitle}：切（{msg}）", $"{EnTitle}: OFF ({msg})"), seconds);
        }

        // ---------- status text (prepared here, drawn on the render thread) ----------
        private volatile string _overlay;
        private string _flash;
        private double _flashUntil;
        private string _overlayKey;

        private void Flash(string s, double seconds) { _flash = s; _flashUntil = Now + seconds; }

        private void UpdateOverlay(double now)
        {
            var c = _config;
            string key;
            bool stuck4 = c != null && c.Enabled && _sawActive && _lastSt == 4 && now - _fourSince > 10.0;
            if (c == null || !c.ShowStatus) key = null;
            else if (c.Enabled) key = $"on|{_sawActive}|{_runRounds}|{_press}|{_roundOpen}|{_runSkips}|{_runRestarts}|{_logShown}|{stuck4}|{FastActive}|{_multLive}|{_multOk}|{MultWant()}|{c.FuelMultiplier}|{_slotMultIdx}";
            else if (_flash != null && now < _flashUntil) key = "flash|" + _flash;
            else key = null;
            if (key == _overlayKey) return;
            _overlayKey = key;
            if (key == null) { _overlay = null; return; }
            if (!c.Enabled) { _overlay = _flash; return; }
            string tail;
            if (IsJa)
            {
                string keyText = string.IsNullOrWhiteSpace(c.ToggleKey) ? "" : $"。{c.ToggleKey} で切";
                string counts = $"これまでに {_runRounds} 回分を押しました" +
                                (_runSkips > 0 || _runRestarts > 0 ? $"。大当たりの動画を {_runSkips} 回飛ばし、{_runRestarts} 回続けて始めました" : "") +
                                (_logShown >= 0 ? $"。もらった品の一覧は {_logShown}/{LogSlots}" : "");
                // _runRounds counts a round from the first press this plugin wrote in it
                tail = !_sawActive ? $"蒸気機関を始めると、最初のキーから押します{keyText}"
                     : stuck4 ? $"結果のあとの場面で 10 秒以上止まっています。画面の会話などを進めてください。{counts}"
                     : _roundOpen && !_press ? $"この回は押しません。この回はご自分で押してください。{counts}"
                     : counts;
                _overlay = $"{JaTitle}：入{(FastActive ? "、速く回す" : "")}{MultText()}（{tail}）";
            }
            else
            {
                string keyText = string.IsNullOrWhiteSpace(c.ToggleKey) ? "" : $". {c.ToggleKey} turns it off";
                string counts = $"rounds pressed: {_runRounds}" +
                                (_runSkips > 0 || _runRestarts > 0 ? $", jackpot movies skipped: {_runSkips}, restarts: {_runRestarts}" : "") +
                                (_logShown >= 0 ? $", item log {_logShown}/{LogSlots}" : "");
                tail = !_sawActive ? $"starts pressing at the first key of the next round{keyText}"
                     : stuck4 ? $"waiting for more than 10 s after the result: please go on with the dialog on screen. {counts}"
                     : _roundOpen && !_press ? $"this round is left to you. {counts}"
                     : counts;
                _overlay = $"{EnTitle}: ON{(FastActive ? ", fast" : "")}{MultText()} ({tail})";
            }
        }

        // 1.2.0: the fuel multiplier in the status text ("" while it is the game's 10 and FuelMultiplier is 10)
        private string MultText()
        {
            var c = _config;
            if (c == null) return "";
            int want = MultWant();
            if (!_multOk)
                return want == GameMult ? "" : T("、燃料の倍率は使えません（わけは記録のファイルに）", ", the fuel multiplier cannot be used (see the log file)");
            if (want == GameMult && _multLive == GameMult) return "";
            if (_slotMultIdx == 0)
                return T($"、燃料の倍率 ×{want} は、ゲームで燃料 10 倍を選んだときに効きます", $", fuel x{want} works with the game's x10 fuel choice");
            string capped = want < c.FuelMultiplier ? T("（この起動では 18 まで。わけは記録に）", " (at most 18 in this session; see the log)") : "";
            if (_multLive == want) return T($"、燃料 ×{want}（1 回 {10 * want:N0}）", $", fuel x{want} ({10 * want:N0} a round)") + capped;
            return T($"、燃料 ×{want} は回の切れ目で切り替えます（いまは ×{_multLive}）", $", fuel x{want} from the next break between rounds (now x{_multLive})") + capped;
        }

        // a fast mode part is on and usable (FastJackpot always has the plugin's own waits)
        private bool FastActive
        {
            get
            {
                var c = _config;
                return c != null && ((c.FastWaits && _waitsOk) || c.FastJackpot || (c.FastResult && _resultOk) || (c.FastEvents && _eventsOk) || (c.FastTalk && _talkOk));
            }
        }

        public void OnImGuiFreeRender()
        {
            var s = _overlay;
            if (s == null) return;
            bool begun = false;
            try
            {
                ImGui.SetNextWindowPos(new Vector2(24, 140), ImGuiCond.Always);
                ImGui.SetNextWindowBgAlpha(0.6f);
                begun = true;
                if (ImGui.Begin("###SteamAutoPressStatus", ImGuiWindowFlags.NoDecoration | ImGuiWindowFlags.AlwaysAutoResize | ImGuiWindowFlags.NoInputs |
                                ImGuiWindowFlags.NoFocusOnAppearing | ImGuiWindowFlags.NoNav | ImGuiWindowFlags.NoSavedSettings))
                    ImGui.TextUnformatted(s);
            }
            catch (Exception e) { WriteOnce("render:" + e.GetType().Name, $"render error: {e.GetType().Name}: {e.Message}"); }
            finally
            {
                if (begun) { try { ImGui.End(); } catch { } }
            }
        }

        // ---------- main loop (game thread) ----------
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private double Now => _clock.Elapsed.TotalSeconds;
        private int _updateErrors;
        private readonly byte[] _blk = new byte[BlockSize];

        public void OnUpdate(float deltaTime)
        {
            try
            {
                var c = _config;
                if (c == null) return;
                double now = Now;
                _frameNo++;
                // 1.2.1: the quiet rank-6 draws only while on, with a multiplier above 10 that this plugin wrote
                _quietOn = _quietReady && c.Enabled && c.QuietRankSixDraws && _multOk && _slotMultIdx == 1 && _multWritten > GameMult && _multLive == _multWritten;
                System.Threading.Volatile.Write(ref _quietStamp, Environment.TickCount64);
                bool front = GameInFront();
                bool down = front && _toggle.IsDown;
                if (down && !_toggleWas) SetEnabled(!c.Enabled, "key " + c.ToggleKey);
                _toggleWas = down;
                if (c.Enabled != _lastEnabled) EnabledChanged(c.Enabled, "another plugin (the menu mod?)");
                if (c.Enabled) Tick(now);
                // 1.2.0, FuelMultiplier: set the table back once the plugin is off or FuelMultiplier is 10 (not in a jackpot;
                // tried again every frame until it is done)
                if (_multWritten != 0 && (!c.Enabled || c.FuelMultiplier == GameMult || !_multOk))
                    RestoreMult(!c.Enabled ? "the plugin is off" : !_multOk ? "FuelMultiplier is not usable" : "FuelMultiplier is 10");
                // FastWaits: set the game's waits back once the plugin is off (key, menu, stop) or FastWaits is switched off
                if (_fwCs != 0 && (!c.Enabled || !c.FastWaits)) RestoreWaits(!c.Enabled ? "the plugin is off" : "FastWaits is off");
                // FastPopups: the same for the pop-up times (in use: FastPopupsTick in Tick)
                if (_fpScreen != 0 && !c.Enabled) RestorePopups("the plugin is off");
                UpdateOverlay(now);
            }
            catch (Exception e)
            {
                if (++_updateErrors <= 20) Write($"update error: {e.GetType().Name}: {e.Message}");
                if (_updateErrors == 1) { try { Log.Error($"[SteamAutoPress] update error (only the first one is written here): {e.GetType().Name}: {e.Message}"); } catch { } }
                try { Stop("update error " + e.GetType().Name, T("思わぬ失敗がありました", "unexpected error")); } catch { }
            }
        }

        private uint BU32(int o) => BitConverter.ToUInt32(_blk, o);
        private int BI32(int o) => BitConverter.ToInt32(_blk, o);
        private float BF32(int o) => BitConverter.ToSingle(_blk, o);

        // a read failed: during a run this stops the plugin; before the first round it only waits
        private void Fail(string why)
        {
            if (_sawActive) Stop("read failed: " + why, T("ゲームの中身を読めませんでした", "could not read the game's data"));
            else
            {
                WriteOnce("wait:" + why, $"waiting (no write): {why}");
                RestoreWaits("a read failed: " + why);   // the plugin stays on and waits; FastWaits is written again when all reads pass
                RestorePopups("a read failed: " + why);
            }
        }

        private static string StateName(uint st) => st switch
        {
            0 => "not in the Steamworks",
            1 or 2 or 3 => "opening",
            4 => "waiting after the result (goes on to 6 or 5 by itself)",
            5 => "waiting for start (the run of rounds ended)",
            6 => "round start",
            7 => "before the first key",
            8 => "keys",
            9 => "after the third key",
            10 => "result",
            11 => "short wait after the result",
            12 => "jackpot",
            13 or 14 => "closing",
            _ => "unknown",
        };

        // a run of rounds: the round states 6..12 and the wait after a result (4), from which the game goes on by itself.
        // State 5 (the run ended) is handled on its own (AutoRestart or stop).
        private static bool InRun(uint st) => st == 4 || (st >= 6 && st <= 12);
        private static string EndText(uint st) => st == 5 ? $"the run of rounds ended (state 5, {StateName(5)})" : $"left the rounds (state {st}, {StateName(st)})";
        // the on-screen reason for EndText, in the language of the config (the name is kept from older versions)
        private string EndJa(uint st) => st == 5 ? T("回が終わりました", "the run of rounds ended") : T("蒸気機関から出ました", "left the Steamworks");

        // the moves between states: log, and the bookkeeping of 4, 5 and 12
        private void OnStateMove(uint prev, uint st, double now)
        {
            if (st == 4) _fourSince = now;
            if (st == 5) { _fiveSince = now; _fiveFrom = prev; }
            if (prev == 12 && (_jpDraws > 0 || _jpHolds > 0))
            {
                Write($"  FAST jackpot: the wait to the next draw set to {_config.FastDrawSeconds:0.###} s {_jpDraws} times (the game's 0.4 s), " +
                      $"the next draw held in {_jpHolds} frames while more than {_config.RewardPopupLimit} rewards waited for a pop-up; " +
                      $"GUI event queue at most {(_queueMaxJp >= 0 ? _queueMaxJp.ToString() : "?")} of {GuiQueueSize}, " +
                      $"rewards waiting for a pop-up at most {(_popupMaxJp >= 0 ? _popupMaxJp.ToString() : "?")} of {PopupCount} in the jackpot");
                _jpDraws = _jpHolds = 0;
            }
            if (prev == 12)
            {
                int q = System.Threading.Interlocked.Exchange(ref _quietSkipped, 0);
                if (q > 0) Write($"  QUIET jackpot: {q} pop-ups of rank-6 draws not queued (the items were given before; see the item log line)");
            }
            if (prev == 12) _holdSince = 0;
            if (st == 12)
            {
                _skipDone = false;
                _lastJpStep = _lastMovieStep = -1;
                _movieSeenAt = _skipAt = 0;
                _jpDraws = _jpHolds = 0;
                _holdSince = 0;
                _queueMaxJp = -1;
                _popupMaxJp = _popupCount;   // this frame's (PopupTick ran before this)
                int q0 = System.Threading.Interlocked.Exchange(ref _quietSkipped, 0);
                if (q0 > 0) Write($"  QUIET: {q0} pop-ups of rank-6 draws left out before this jackpot (an earlier jackpot not seen to its end)");
                if (_lastRoundOurs) _jackpotAfterOurs = true;
            }
            if (_restartAt > 0 && (st == 7 || st == 8))
            {
                Write($"  RESTART taken: state {prev} -> {st} ({StateName(st)}) {(now - _restartAt) * 1000:0} ms after it (StartRound ran)");
                _restartAt = 0;
            }
            if (prev == uint.MaxValue) return;   // first tick of this run
            if (st == 4)
                Write($"state {prev} -> 4 ({StateName(4)}): event {BI32(OffEvent)}, its phase {BI32(OffEventPhase)}, queued {BitConverter.ToInt64(_blk, OffQueued)}; {SlotText()}");
            else if (st == 5)
                Write($"state {prev} -> 5 ({StateName(5)}): {SlotText()}; item log {LogCountText()}");
            else if (st == 11)
                Write($"state {prev} -> 11 ({StateName(11)}): then state {BU32(OffNextState)}; jackpot pending {_blk[OffJackpot]}, bonus type rolled {BI32(OffBonusType)}, event {BI32(OffEvent)}");
            else if (st == 12)
                Write($"state {prev} -> 12 ({StateName(12)}); {SlotText()}; after a round of this plugin: {_lastRoundOurs}");
            else if (prev == 4)
                Write($"state 4 -> {st} ({StateName(st)}){(st == 6 ? ": the game went on to the next round by itself" : "")}");
        }

        // after the payout (states 10..12)
        private string PayoutText() => $"jackpot pending {_blk[OffJackpot]}, bonus type rolled {BI32(OffBonusType)}, event {BI32(OffEvent)}, " +
                                       $"box full converted {_blk[OffBoxFull]}, item log {LogCountText()}; {SlotText()}";

        // the game's GetCurrentSlot: [UD+0xA8] + [UD+0xA0] * 0x26CC00
        private bool TryGetSlot(out long slot, out int idxA0, out int idxEC)
        {
            slot = 0; idxA0 = -1; idxEC = -1;
            if (!TryRead(_exe + RvaUserData, out long ud) || !Plausible(ud)) return false;
            if (!TryRead(ud + 0xA0, out idxA0) || idxA0 < 0 || idxA0 > 2) return false;
            if (!TryRead(ud + 0xA8, out long sbase) || !Plausible(sbase)) return false;
            if (!TryRead(ud + 0xEC, out idxEC)) idxEC = -1;
            slot = sbase + idxA0 * SlotSize;
            return true;
        }

        private string SlotText()
        {
            if (!TryGetSlot(out long slot, out _, out _)) return "save slot NOT readable";
            if (!TryRead(slot + OffMode, out uint mode) || !TryRead(slot + OffGauge, out ushort gauge) || !TryRead(slot + OffBonusTime, out byte bt)
                || !TryRead(slot + OffNatural, out int natural) || !TryRead(slot + OffStored, out int stored)) return "save slot NOT readable";
            return $"mode {mode}, gauge {gauge}, bonus time {bt}, fuel natural {natural} stored {stored}";
        }

        // ---------- the item log (cs+0x18, 44 entries, count cs+0x438) ----------
        private long LogCount() => BitConverter.ToInt64(_blk, OffLogCount);
        private string LogCountText() { long n = LogCount(); return $"{n}/{LogSlots}"; }

        private HashSet<int> LogIds(long n)
        {
            var ids = new HashSet<int>();
            for (int i = 0; i < n && i < LogSlots; i++) ids.Add(BI32(OffLog + i * 0x18 + 8));
            return ids;
        }

        // the ids of rows of rank 4, 5 and 6 (the jackpot draws) in reward table `only` (0..5), or in all six tables when
        // only < 0; null when a read fails or the one table asked for is missing
        private HashSet<int> JackpotIds(int only, out string note)
        {
            note = null;
            if (!_tablesOk) { note = "tables not used"; return null; }
            var ids = new HashSet<int>();
            int first = only < 0 ? 0 : only, end = only < 0 ? 6 : only + 1;
            for (int t = first; t < end; t++)
            {
                if (!TryRead(_exe + RvaTables + t * 8, out long tab)) { note = $"table {t} pointer not readable"; return null; }
                if (tab == 0)
                {
                    if (only >= 0) { note = $"table {t} is 0"; return null; }
                    continue;
                }
                if (!Plausible(tab) || !TryRead(tab + 0xB8, out uint count) || !TryRead(tab + 0xC8, out long rows)) { note = $"table {t} not readable"; return null; }
                if (count == 0) continue;
                if (count > 4096 || !Plausible(rows)) { note = $"table {t}: {count} rows at 0x{rows:X}"; return null; }
                var ptrs = new byte[count * 8];
                if (!TryReadBytes(rows, ptrs, ptrs.Length)) { note = $"table {t} rows not readable"; return null; }
                var row = new byte[8];
                for (int i = 0; i < count; i++)
                {
                    long r = BitConverter.ToInt64(ptrs, i * 8);
                    if (r == 0) continue;
                    if (!Plausible(r) || !TryReadBytes(r + 8, row, 8)) { note = $"table {t} row {i} not readable"; return null; }
                    int rank = BitConverter.ToInt32(row, 0), id = BitConverter.ToInt32(row, 4);
                    if (rank >= 4 && rank <= 6) ids.Add(id);
                }
            }
            return ids;
        }

        // the reward table the jackpot draws from, as the game picks it: the season index is the dword
        // [[[RvaNet] + 0x55180 + 0x1020] + 0x416DD0] (0 when that pointer is 0 or the value is above 10); 6..10 -> table
        // 1..5 ([RvaTables + 8] .. [RvaTables + 0x28]), anything else -> table 0 ([RvaTables]). -1 when it cannot be read.
        private int ActiveTable(out string note)
        {
            note = null;
            if (!_seasonOk) { note = "table choice not used: " + _seasonNote; return -1; }
            if (!TryRead(_exe + RvaNet, out long net) || !Plausible(net)) { note = "season index: the network object is not readable"; return -1; }
            if (!TryRead(net + 0x55180 + 0x1020, out long p)) { note = "season index: its pointer is not readable"; return -1; }
            uint s = 0;
            if (p != 0)
            {
                if (!Plausible(p) || !TryRead(p + 0x416DD0, out s)) { note = "season index: not readable"; return -1; }
                if (s > 10) s = 0;
            }
            note = $"season index {s}";
            return s >= 6 ? (int)s - 5 : 0;
        }

        // whether the payout of the coming round can set the jackpot, worked out as the payout does:
        // a round without a miss has 3 hits, its gain is gain(row, idx 2 + (cs+0x4A9 != 0), mode) and the jackpot comes
        // when gauge + gain >= threshold (AddGauge caps the gauge at the threshold). bonus: cs+0x4A9 of the round (0 / 1), or -1
        // when it is not known yet (then the larger of the two gains is used). null when it cannot be worked out.
        private bool? JackpotReachable(int gauge, uint mode, uint row, int bonus, out string note)
        {
            note = null;
            if (!_gaugeOk) { note = "jackpot forecast not used: " + _gaugeNote; return null; }
            if (!TryGetSlot(out long slot, out _, out _) || !TryRead(slot + OffGaugeFlags, out uint flags)) { note = "the gauge flags slot+0x48 are not readable"; return null; }
            int threshold = (flags & 0x10) == 0 ? 500 : (flags & 0x20) != 0 ? 1000 : 750;   // as the game's threshold
            uint r = mode == 3 ? 0u : row;                                                     // the gain: row 0 in mode 3
            if (!TryRead(_exe + RvaGainTable, out long tab) || !Plausible(tab) || !TryRead(tab + 0xB8, out uint count) || !TryRead(tab + 0xC8, out long rows))
            { note = "the gauge gain table is not readable"; return null; }
            if (r >= count || !Plausible(rows) || !TryRead(rows + 8L * r, out long rp) || !Plausible(rp))
            { note = $"gauge gain row {r} is not readable ({count} rows)"; return null; }
            var b = new byte[2];
            if (!TryReadBytes(rp + 8 + 2, b, 2)) { note = $"the gauge gain of row {r} is not readable"; return null; }
            int Scale(byte x) => mode == 3 ? 2 * x : mode == 2 ? x / 2 : x;                // doubled in mode 3, halved in mode 2
            int gain = bonus == 0 ? Scale(b[0]) : bonus > 0 ? Scale(b[1]) : Math.Max(Scale(b[0]), Scale(b[1]));
            bool reach = gauge + gain >= threshold;
            note = $"gauge {gauge} + gain {gain} {(reach ? ">=" : "<")} threshold {threshold}" +
                   (bonus < 0 ? $" (gain: the larger of {Scale(b[0])} and {Scale(b[1])}, row {r}, mode {mode})" : $" (row {r}, idx {2 + bonus}, mode {mode})");
            return reach;
        }

        // null when the payouts of the coming round cannot fill the log beyond 44 entries: entries + newLane + jackpot ids <= 44.
        // newLane: 1 when the reward of the round (or of a round not drawn yet) can be a new id. multIdx: slot+0x26A548.
        // jackpot: false when the round cannot reach a jackpot (JackpotReachable): then no jackpot id is counted. true or null
        // (not known): the rank 4..6 ids of the reward table the jackpot draws from (the six tables together when that table
        // is not known) that are not in the log yet, at most 2 x mult + 8 (all 2 x mult + 8 when no table can be read).
        private string ItemLogBlocker(int newLane, int multIdx, bool? jackpot, string jpNote, out string detail)
        {
            long n = LogCount();
            detail = $"item log {n}/{LogSlots}";
            if (n < 0 || n > LogSlots) return $"the item log count cs+0x438 is {n} (not 0..{LogSlots})";
            int j;
            string jText;
            if (jackpot == false)
            {
                j = 0;
                jText = $"no jackpot possible ({jpNote})";
            }
            else
            {
                var log = LogIds(n);
                uint mult = LiveMult(multIdx);   // the game: table[idx < 2 ? idx : 0]; 1.2.0: read each time (FuelMultiplier)
                if (mult == 0) mult = MultMax;   // not readable: the most draws
                int cap = (int)Math.Min(2u * mult + 8u, 2u * MultMax + 8u);
                int active = ActiveTable(out var tNote);
                HashSet<int> jp = null;
                string src = tNote;
                if (active >= 0)
                {
                    jp = JackpotIds(active, out var note1);
                    src = jp != null ? $"{jp.Count} jackpot ids in reward table {active}, {tNote}" : $"reward table {active} ({tNote}): {note1}";
                }
                if (jp == null)
                {
                    jp = JackpotIds(-1, out var note6);
                    src += jp != null ? $"; {jp.Count} jackpot ids in the six tables" : $"; tables: {note6}";
                }
                j = jp == null ? cap : Math.Min(cap, jp.Count(id => !log.Contains(id)));
                jText = $"jackpot {(jackpot == true ? "possible" : "not ruled out")} ({jpNote}), new jackpot ids at most {j} (draws {cap}, {src})";
            }
            detail = $"item log {n}/{LogSlots}, new reward id {newLane}, {jText}";
            if (n + newLane + j > LogSlots) return $"the item log could pass {LogSlots} entries ({detail}); its 45th entry would be written over cs+0x440..0x44F (the gain row and the state of the minigame)";
            return null;
        }

        // the input gate of the Steamworks GUI: a real key counts only while it is open
        private bool GuiOpen(long cs, out string why)
        {
            why = null;
            if (!TryRead(cs + OffGuiObj, out long gui) || !Plausible(gui)) { why = "the Steamworks GUI object cs+0x7D0 is not readable"; return false; }
            if (!TryRead(gui + 0x229C, out uint flags) || !TryRead(gui + 0x22C1, out byte b1) || !TryRead(gui + 0x22C2, out byte b2))
            { why = "the input gate of the Steamworks GUI is not readable"; return false; }
            if ((flags & (1u << 10)) != 0 || (b1 == 0 && b2 == 0)) { why = $"the Steamworks GUI does not take input now (0x{flags:X}, {b1}, {b2})"; return false; }
            return true;
        }

        private void Tick(double now)
        {
            if (!TryRead(_exe + RvaFacility, out long fac)) { Fail("the sFacility pointer"); return; }
            if (fac == 0)
            {
                RestoreMult("left the Steamworks");    // 1.2.0: nothing reads the table outside the Steamworks
                RestoreWaits("left the Steamworks");   // writes nothing while sFacility is 0: the object is kept until it is seen again
                RestorePopups("left the Steamworks");  // only while the screen is in sMhGUI's GUI list; else kept and tried again
                if (_sawActive) Stop("left the Steamworks (sFacility is 0)", T("蒸気機関から出ました", "left the Steamworks"));
                return;
            }
            if (!Plausible(fac)) { Fail($"sFacility 0x{fac:X} is not a pointer"); return; }
            long cs = fac + CsOffset;
            if (!TryReadBytes(cs, _blk, BlockSize)) { Fail("cSteamControl"); return; }
            long vt = BitConverter.ToInt64(_blk, 0);
            if (vt != _exe + RvaSteamVtbl) { Fail($"cs+0 is 0x{vt:X}, not the cSteamControl vtable"); return; }
            uint st = BU32(OffState);
            byte step = _blk[OffStep];
            uint mask = BU32(OffMask);
            byte buf = _blk[OffBuffer];
            _logShown = (int)Math.Clamp(LogCount(), -1, 999);
            if (!PopupTick(cs, st)) return;   // 1.1.1: the reward pop-ups; false: the screen's data is not as expected and the plugin stopped
            FastWaitsTick(cs, st, now);
            FastPopupsTick(st, now);          // 1.1.2
            MultTick(cs, st, now);            // 1.2.0

            // 1) the result of the last write
            if (_pending != null)
            {
                var p = _pending;
                if (buf == 0xFF)
                {
                    bool taken = (mask & (1u << p.Key)) != 0 && (step > p.Step || st != 8);
                    Write($"  TAKEN round {p.Round} step {p.Step} key {p.Key}: {(taken ? "pressed" : "NOT pressed")}; now mask 0x{mask:X}, step {step}, hits {_blk[OffHits]}, misses {_blk[OffMisses]}, " +
                          $"score {BI32(OffScore)}, state {st}, after {(now - p.At) * 1000:0} ms");
                    _pending = null;
                    if (!taken)
                    {
                        if (!InRun(st)) Stop($"{EndText(st)} before the press was taken; the game cleared the buffer", EndJa(st));
                        else Stop("the game set the buffer back without the press (a key pressed by hand in the same frame?)", T("押した操作がゲームに受け取られませんでした", "the game did not take the key press"));
                        return;
                    }
                }
                else if (buf == p.Key)
                {
                    if (!InRun(st)) { Stop($"{EndText(st)} while key {p.Key} was waiting in the buffer", EndJa(st)); return; }
                    if (now - p.At > 10.0) { Stop($"the press (key {p.Key}) was not taken in 10 s (state {st}, dialog {_blk[OffDialog]})", T("押した操作がゲームに受け取られませんでした", "the game did not take the key press")); return; }
                    return;   // not taken yet: wait, write nothing
                }
                else
                {
                    Stop($"the buffer changed to {buf} while key {p.Key} was waiting in it", T("思わぬ値がありました", "unexpected value in the game"));
                    return;
                }
            }

            // 2) where the minigame is
            if (st > 14) { Fail($"state {st} is not a known state"); return; }
            if (st != _lastSt) { OnStateMove(_lastSt, st, now); _lastSt = st; }
            if (st != 4) _lastEvent4 = 0;
            long queued = GuiQueueCount();   // for the log (PACE and jackpot lines)
            if (queued > _queueMaxPace) _queueMaxPace = queued;
            if (st == 12 && queued > _queueMaxJp) _queueMaxJp = queued;
            // a restart must lead to a new round (state 7 / 8) within 1 s
            if (_restartAt > 0 && now - _restartAt > 1.0)
            {
                Stop($"the restart was not taken: state {st} ({StateName(st)}) {(now - _restartAt) * 1000:0} ms after it", T("続けて始める操作がゲームに受け取られませんでした", "the game did not take the restart"));
                return;
            }
            if (st == 5)
            {
                _roundOpen = false;
                StateFive(cs, now);
                return;
            }
            if (!InRun(st))
            {
                if (_sawActive) Stop(EndText(st), EndJa(st));
                else { RestoreWaits(EndText(st)); RestorePopups(EndText(st)); }   // written only in 4..12: written again when the rounds come back
                _roundOpen = false;
                return;
            }
            // the payout of a round closed in state 9 has run once the game is in 10..12
            if (_payoutRound != 0 && st != 9)
            {
                Write(st >= 10 && st <= 12 ? $"ROUND {_payoutRound} payout (state {st}, {StateName(st)}): {PayoutText()}"
                                           : $"ROUND {_payoutRound} payout: not seen (state {st}, {StateName(st)} came first)");
                _payoutRound = 0;
            }
            if (st == 4)
            {
                // the wait after a result: the game goes on to 6 (next round) or 5 (run ended) by itself. Nothing is written
                // but the end of the event the game waits for (FastEvents).
                if (_roundOpen) CloseRound(st);
                // 1.1.2, FastTalk: a bonus time starts (events 1 and 5); its camera follows
                int ev4 = BI32(OffEvent);
                if (ev4 == 1 || ev4 == 5)
                {
                    if (ev4 != _lastEvent4) _bonusSeq++;
                    _bonusStartAt = now;
                }
                _lastEvent4 = ev4;
                FastEvent(cs);
                return;
            }
            if (!_sawActive) { _sawActive = true; Write($"Steamworks rounds seen (state {st}, {StateName(st)})"); }
            if (st == 12) JackpotMovie(now);

            bool inRound = st == 7 || st == 8;
            if (!inRound)
            {
                if (_roundOpen) CloseRound(st);
                FastAfterResult(cs, st, now);   // states 10, 11, 12 (FastResult, FastJackpot, the jackpot hold)
                return;
            }
            if (!_roundOpen)
            {
                if (step != 0 || (mask & 7) != 0)
                {
                    WriteOnce($"mid:{_roundNo}", $"switched on in the middle of a round (step {step}, mask 0x{mask:X}): this round is left to the player");
                    return;
                }
                OpenRound(cs, st);
                if (!_config.Enabled) return;
            }

            // 3) one press
            if (st != 8 || !_press || _pending != null) return;
            if ((mask & ~_ourMask) != 0)
            {
                _press = false;
                Write($"round {_roundNo}: a key was pressed by hand (mask 0x{mask:X}, ours 0x{_ourMask:X}): this round is left to the player");
                return;
            }
            if (step > 2) return;
            float lockT = BF32(OffLock), chatT = BF32(OffChatter);
            if (!(lockT <= 0f) || !(chatT <= 0f) || _blk[OffDialog] == 1) return;
            if (buf != 0xFF) return;   // the game's own buffer holds a key (pressed by hand during the result): the game takes it first
            byte k = _blk[OffAnswer + step];
            if (k > 2 || (mask & (1u << k)) != 0)
            {
                _press = false;
                Write($"round {_roundNo} step {step}: answer key {k} cannot be pressed (mask 0x{mask:X}): this round is left to the player");
                return;
            }
            // the input gate; 1.1.2, FastTalk: shut only by the hunter's camera after a bonus-time change
            bool talk = false;
            if (!GuiOpen(cs, out var gw))
            {
                if (!GuiShut(cs, step, now, gw)) return;
                talk = true;
            }
            else if (_guiShutSince >= 0)
            {
                Write($"  round {_roundNo} step {step}: the Steamworks screen takes input again after {(now - _guiShutSince) * 1000:0} ms" +
                      (_talkKeysInShut > 0 ? $" ({_talkKeysInShut} keys written meanwhile with FastTalk)" : ""));
                _guiShutSince = -1;
                _talkKeysInShut = 0;
            }
            if (QueueBlocker() is string qb) { QueueWait("key", $"round {_roundNo} step {step}: the key waits, {qb}"); return; }
            // 1.1.1: the key that ends the round (its reward goes to the screen's list of rewards waiting for a pop-up)
            if (step == 2 && PopupBlocker() is string pb) { PopupWait($"round {_roundNo} step 2: the key that ends the round waits, {pb}"); return; }
            // 1.1.2: the key that ends the round, spread out evenly (EvenRounds)
            if (step == 2 && EvenBlocker(now) is string evb) { EvenWait($"round {_roundNo} step 2: the key that ends the round waits, {evb}"); return; }
            if (_config.SoloOnly)
            {
                var why = SoloBlocker();
                if (why != null) { Stop("solo only: " + why, T("一人のときだけ動きます", "only works when you are alone (SoloOnly)")); return; }
            }
            if (!TryWrite(cs + OffBuffer, k, out var err)) { Stop("write failed: " + err, T("書き込みに失敗しました", "a memory write failed")); return; }
            _pending = new Pending { Round = _roundNo, Step = step, Key = k, At = now };
            if (step == 2 && _evenAt > 0) _evenTokens = Math.Max(0.0, _evenTokens - 1);   // EvenRounds (only while it is in use)
            if (talk) { _run.TalkKeys++; _tot.TalkKeys++; _talkKeysInShut++; }
            if (_ourMask == 0) { _runRounds++; _totRounds++; }   // the first press this plugin wrote in this round
            _ourMask |= 1u << k;
            _runPresses++;
            _totPresses++;
            Write($"PRESS round {_roundNo} step {step} key {k} ({KeyName(k)}): wrote cs+0x483 = {k} at 0x{cs + OffBuffer:X}, read back {k}; " +
                  $"before: mask 0x{mask:X}, hits {_blk[OffHits]}, lock {lockT:0.000}, chatter {chatT:0.000}");
        }

        private static string KeyName(int k) => k switch { 0 => "A?", 1 => "W?", 2 => "D?", _ => "?" };

        private string Answer() => $"{_blk[OffAnswer]}-{_blk[OffAnswer + 1]}-{_blk[OffAnswer + 2]}";

        private string LaneText(int i)
        {
            int o = OffLanes + i * 0x18;
            return $"rank {BI32(o + 0x10)}: id {BI32(o + 8)} x{BI32(o + 0xC)} (kind {BI32(o + 0x14)})";
        }

        // ---------- state 5: AutoRestart or stop ----------
        private void StateFive(long cs, double now)
        {
            if (!_sawActive) return;   // switched on before the first round: the player starts it
            if (_restartAt > 0) return; // a restart is under way (checked in Tick)
            var c = _config;
            bool afterJackpot = _jackpotAfterOurs && (_fiveFrom == 4 || _fiveFrom == 12);
            if (!afterJackpot) { Stop($"{EndText(5)}, from state {_fiveFrom}, not after a jackpot of a round this plugin pressed", EndJa(5)); return; }
            if (!c.AutoRestart) { Stop($"{EndText(5)} after a jackpot; AutoRestart is off", T("大当たりのあとで回が終わりました", "the run of rounds ended after a jackpot")); return; }
            if (!_restartOk) { Stop($"{EndText(5)} after a jackpot; AutoRestart is not usable: {_restartNote}", T("大当たりのあとで回が終わりました", "the run of rounds ended after a jackpot")); return; }

            // the conditions of the game's own state 5 code
            if (_blk[OffDialog] == 1) { Stop("a dialog is open in state 5", T("確認の画面が出ています", "a dialog is open")); return; }
            float lockT = BF32(OffLock), chatT = BF32(OffChatter);
            if (!(lockT <= 0f) || !(chatT <= 0f)) { WaitFive(now, $"the input lock {lockT:0.000} / {chatT:0.000}"); return; }
            if (!GuiOpen(cs, out var gw)) { WaitFive(now, gw); return; }
            if (now - _lastRestartAt < 2.0) { Stop("two restarts within 2 s", T("思わぬ動きがありました", "unexpected behaviour of the game")); return; }

            // the fuel, as the game's HasEnoughFuel (or modes 1..3), and the gauge must be 0
            if (!TryGetSlot(out long slot, out _, out _)
                || !TryRead(slot + OffNatural, out int natural) || !TryRead(slot + OffStored, out int stored) || !TryRead(slot + OffMode, out uint mode)
                || !TryRead(slot + OffMult, out byte mult) || !TryRead(slot + OffGauge, out ushort gauge))
            { Stop("the save slot could not be read before the restart", T("セーブデータを読めませんでした", "could not read the save data")); return; }
            if (gauge != 0) { Stop($"after the jackpot the gauge is {gauge}, not 0", T("大当たりのあとのゲージが 0 ではありません", "the gauge is not 0 after the jackpot")); return; }
            bool takesFuel = unchecked(mode - 1) > 2;
            uint liveMult = LiveMult(mult);   // 1.2.0: the table as it is now (FuelMultiplier)
            if (liveMult == 0) { Stop("the fuel multiplier table is not readable or not 1..1000 before the restart", T("燃料の倍率を読めませんでした", "could not read the fuel multiplier")); return; }
            int cost = 10 * (int)liveMult;
            if (takesFuel)
            {
                if (natural + stored < cost) { Stop($"out of fuel: natural {natural} + stored {stored} < cost {cost}", T("燃料がなくなりました", "out of fuel")); return; }
            }
            if (c.SoloOnly)
            {
                var why = SoloBlocker();
                if (why != null) { Stop("solo only: " + why, T("一人のときだけ動きます", "only works when you are alone (SoloOnly)")); return; }
            }
            // the gauge is 0 here: the first round after the restart reaches a jackpot only when its gain alone reaches the
            // threshold (its cs+0x4A9 is not known yet: the larger gain is used). OpenRound checks that round again.
            var jpReach = JackpotReachable(gauge, mode, BU32(OffGainRow), -1, out var jpNote);
            var full = ItemLogBlocker(1, mult, jpReach, jpNote, out var logDetail);
            if (full != null) { Stop(full, T("もらった品の一覧が残り少ないので止めました。蒸気機関を出て入り直してください", "the item log is almost full; leave the Steamworks and enter it again")); return; }
            // 1.1.1: the handler of the start event hides the screen's status panel through its parts. Restart only when the
            // screen was found in this frame, its status panel is set up and its data passed the checks (PopupTick stops the
            // plugin when they do not).
            if (_popupOk && (!_popupReadable || !_screenSetUp))
            {
                Stop($"the Steamworks screen could not be checked before the restart ({(_popupReadable ? "its status panel is not set up" : _popupWhy ?? "not read")})",
                     T("蒸気機関の画面を確かめられなかったので、続けて始めませんでした", "could not check the Steamworks screen, so the next run was not started"));
                return;
            }

            // the start, as the start key in state 5: cs+0x46C = cs+0x464, cs+0x444 = 6, the sound event, the start event.
            // FastJackpot: cs+0x46C = the shorter of cs+0x464 and cs+0x468 (0.1 s, the wait the game itself writes before a
            // round it starts on its own, after the result or an event; with FastWaits both hold FastWaitSeconds).
            // The two writes come first so that a failed write leaves no event behind; no game code runs in between.
            float startLock = BF32(OffStartLock), resultWait = BF32(OffResultWait);
            if (!(startLock >= 0f && startLock <= 5f)) { Stop($"cs+0x464 is {startLock}", T("思わぬ値がありました", "unexpected value in the game")); return; }
            string lockNote = "cs+0x464, as the start key";
            if (c.FastJackpot)
            {
                if (!(resultWait >= 0f && resultWait <= 5f)) { Stop($"cs+0x468 is {resultWait}", T("思わぬ値がありました", "unexpected value in the game")); return; }
                lockNote = resultWait < startLock ? $"FastJackpot: cs+0x468 instead of cs+0x464 ({startLock:0.000} s)" : "cs+0x464, not longer than cs+0x468";
                startLock = Math.Min(startLock, resultWait);
            }
            Write($"RESTART (as the start key in state 5): mode {mode}, fuel natural {natural} stored {stored}, cost {(takesFuel ? cost.ToString() : "none")}, gauge {gauge}, {logDetail}; " +
                  (_popupReadable ? $"rewards waiting for a pop-up {_popupCount} of {PopupCount}, the screen's status panel as expected" : "the reward pop-up list is not checked (its start check is not usable)"));
            if (!TryWrite(cs + OffLock, startLock, out var err) || !TryWrite(cs + OffState, 6u, out err)) { Stop("restart write failed: " + err, T("書き込みに失敗しました", "a memory write failed")); return; }
            _fnSound((nint)cs, (nint)(_exe + RvaStartName));
            _fnStart((nint)cs);
            _restartAt = now;
            _lastRestartAt = now;
            _jackpotAfterOurs = false;
            _runRestarts++;
            _totRestarts++;
            Write($"  RESTART written: cs+0x46C = {startLock:0.000} ({lockNote}), cs+0x444 = 6; called exe+0x{RvaSound:X} (snd_unique_steam_start) and exe+0x{RvaStartFn:X}");
        }

        private void WaitFive(double now, string what)
        {
            if (now - _fiveSince > 5.0) Stop($"could not restart within 5 s: {what}", T("続けて始められませんでした", "could not start the next run"));
            else WriteOnce($"five:{_runRestarts}:{what.Split(' ')[0]}", $"restart waits: {what}");
        }

        // ---------- state 12: SkipResults ----------
        private void JackpotMovie(double now)
        {
            int jp = BI32(OffJpStep);
            if (jp != _lastJpStep)
            {
                Write($"  jackpot step {_lastJpStep} -> {jp}, draws left {BI32(OffJpLeft)}{(_skipAt > 0 && jp == 2 ? $", {(now - _skipAt) * 1000:0} ms after the skip" : "")}");
                _lastJpStep = jp;
            }
            var c = _config;
            if (!c.SkipResults || !_skipOk || !_lastRoundOurs || _skipDone) return;
            if (jp == 0) return;                       // the movie is started in this step
            if (jp != 1) { _skipDone = true; Write($"  jackpot movie not skipped: the jackpot is already at step {jp}"); return; }

            // the stage object and its movie, read as the game's movie update reads them
            if (!TryRead(_exe + RvaStage, out long stage) || !Plausible(stage) || !TryRead(stage, out long svt) || svt != _exe + RvaStageVtbl)
            { SkipWait("the stage object is not readable or not of the expected type"); return; }
            if (!TryRead(stage + 0x3E4, out int ms)) { SkipWait("the movie step is not readable"); return; }
            if (ms != _lastMovieStep)
            {
                Write($"  movie step {_lastMovieStep} -> {ms}");
                _lastMovieStep = ms;
                if (ms == 2) _movieSeenAt = now;
            }
            if (ms == 0 || ms == 3) { _skipDone = true; Write($"  jackpot movie not skipped: movie step {ms} (no movie here, or it is ending)"); return; }
            if (ms != 2) return;                       // 1: being loaded
            double movieWait = c.FastJackpot ? 0.0 : 0.2;
            if (now - _movieSeenAt < movieWait) return;   // let the movie start first (FastJackpot: no wait; the game takes the key from now on)
            bool movieNew = now - _movieSeenAt < 0.3;     // its frame and frame count may not be ready yet: try again, do not give up
            if (!TryRead(stage + 0x438, out byte flag)) { SkipWait("the skip flag is not readable"); return; }
            if (flag != 0) { _skipDone = true; Write("  jackpot movie: the skip is already running (the skip key pressed by hand?)"); return; }
            if (!TryRead(stage + 0x4B0, out long movie) || !Plausible(movie) || !TryRead(movie, out long mvt) || mvt != _exe + RvaMovieVtbl
                || !TryRead(movie + 0xC, out byte alive) || (alive & 0xE) == 0 || !TryRead(movie + 0x138, out long stream) || stream == 0
                || !TryRead(movie + 0x178, out float frameF))
            { SkipWait("the movie object is not readable or not playing"); return; }
            if (!TryRead(_exe + RvaMhGui, out long mhGui) || !Plausible(mhGui) || !TryRead(mhGui + 0x146CA, out byte guiBusy))
            { SkipWait("sMhGUI is not readable"); return; }
            if (guiBusy != 0) { SkipWait($"the game does not take the skip key now ([sMhGUI+0x146CA] = {guiBusy})"); return; }
            if (!TryRead(_exe + RvaFadeOwner, out long fadeOwner) || !Plausible(fadeOwner) || !TryRead(fadeOwner, out long fvt) || fvt != _exe + RvaFadeOwnerVtbl)
            { SkipWait("the fade object is not readable or not of the expected type"); return; }
            if (!TryRead(_exe + RvaFadeSeconds, out float seconds)) { SkipWait("the fade time is not readable"); return; }
            int frame = float.IsFinite(frameF) && frameF > -1e9f && frameF < 1e9f ? (int)frameF : -1;   // cvttss2si
            int total = _fnFrames((nint)movie);
            int last = total - 1;
            // the game ignores the key in the last 10 frames: frame > last - 10, compared unsigned
            if ((frame < 0 || total < 11) && movieNew) { SkipWait("the movie's frame or frame count is not ready yet"); return; }
            if (frame < 0 || total < 11 || (uint)frame > (uint)(last - 10))
            { _skipDone = true; Write($"  jackpot movie not skipped: frame {frame} of {total} (the game ignores the skip key in the last 10 frames)"); return; }
            // SoloOnly again: a hunter may have joined since the round's last key write
            if (c.SoloOnly && SoloBlocker() is string why) { Stop("solo only: " + why + " (before the jackpot movie skip)", T("一人のときだけ動きます", "only works when you are alone (SoloOnly)")); return; }

            // the skip, as the skip key does it: the fade-out (0.15 s) and the flag; the flag first so that a failed write
            // leaves no fade behind. When the fade is done the game sets the movie to its last frame and ends it.
            if (!TryWrite(stage + 0x438, (byte)1, out var err)) { Stop("skip flag write failed: " + err, T("書き込みに失敗しました", "a memory write failed")); return; }
            _fnFadeOut((nint)(fadeOwner + 0x38), seconds, 0);
            _skipDone = true;
            _skipAt = now;
            _runSkips++;
            _totSkips++;
            Write($"SKIP jackpot movie (as the skip key): frame {frame} of {total}, {(now - _movieSeenAt) * 1000:0} ms after it began (wait {movieWait:0.0} s); wrote [stage+0x438] = 1, called exe+0x{RvaFadeOut:X}(fade, {seconds:0.00} s, 0)");
        }

        private void SkipWait(string why) => WriteOnce($"skip:{_runSkips}:{why}", $"  jackpot movie skip waits: {why}");

        // the first key of a round: read everything once and decide whether this plugin presses it
        private void OpenRound(long cs, uint st)
        {
            var c = _config;
            _roundOpen = true;
            _roundNo++;
            // timing (for measuring the speed): since the last round opened in this run, and every 100 rounds
            double now = Now;
            string timing = _openRounds == 0 ? "first round of this run"
                          : $"{(now - _openAt) * 1000:0} ms / {_frameNo - _openFrame} frames since the last round began";
            if (_openRounds == 0) { _firstOpenAt = _paceAt = now; _paceFrame = _frameNo; }
            _openRounds++;
            _openAt = now;
            _openFrame = _frameNo;
            if (_openRounds % 100 == 1 && _openRounds > 1)
            {
                double s = now - _paceAt;
                long f = _frameNo - _paceFrame;
                Write($"PACE: the last 100 round starts took {s:0.00} s ({(s > 0 ? 100 / s * 60 : 0):0} per minute), {f} frames ({(s > 0 ? f / s : 0):0} per second); " +
                      $"GUI event queue at most {(_queueMaxPace >= 0 ? _queueMaxPace.ToString() : "?")} of {GuiQueueSize}; " +
                      $"rewards waiting for a pop-up at most {(_popupMaxPace >= 0 ? _popupMaxPace.ToString() : "?")} of {PopupCount}; " +
                      $"frames the key that ends a round waited for the pop-ups in this run {_run.KeyWaits}");
                _paceAt = now;
                _paceFrame = _frameNo;
                _queueMaxPace = -1;
                _popupMaxPace = -1;
            }
            _press = false;
            _ourMask = 0;
            _lastRoundOurs = false;
            _jackpotAfterOurs = false;
            byte a0 = _blk[OffAnswer], a1 = _blk[OffAnswer + 1], a2 = _blk[OffAnswer + 2];
            int takenN = BI32(OffTakenNatural), takenS = BI32(OffTakenStored);
            byte lucky = _blk[OffLucky], bonus = _blk[OffBonus];

            // save slot (the game's GetCurrentSlot: [UD+0xA8] + [UD+0xA0] * 0x26CC00)
            bool slotOk = false;
            int natural = 0, stored = 0;
            uint mode = 0;
            byte mult = 0, bonusTime = 0;
            ushort gauge = 0;
            if (TryGetSlot(out long slot, out int idxA0, out int idxEC))
            {
                slotOk = TryRead(slot + OffNatural, out natural) && TryRead(slot + OffStored, out stored) && TryRead(slot + OffMode, out mode)
                         && TryRead(slot + OffMult, out mult) && TryRead(slot + OffGauge, out gauge) && TryRead(slot + OffBonusTime, out bonusTime);
                if (idxEC != idxA0) WriteOnce($"slot:{idxA0}:{idxEC}", $"note: save slot index UD+0xA0 = {idxA0}, UD+0xEC = {idxEC} (the game reads +0xA0 here)");
            }
            bool takesFuel = slotOk && unchecked(mode - 1) > 2;   // StartRound skips the fuel in modes 1..3
            uint liveMult = _costOk && slotOk ? LiveMult(mult) : 0u;   // 1.2.0: the table as it is now (not changed since StartRound)
            int cost = liveMult > 0 ? 10 * (int)liveMult : -1;
            _slotMultIdx = slotOk ? mult : -1;

            Write($"ROUND {_roundNo} (state {st}): answer {a0}-{a1}-{a2} (step -> key), lucky {lucky}, bonus {bonus}; " +
                  (slotOk ? $"mode {mode}, fuel natural {natural} stored {stored} (this round took {(takesFuel ? $"{takenN} natural + {takenS} stored" : "none")}, cost {(cost >= 0 ? cost.ToString() : "?")}), " +
                            $"gauge {gauge}, bonus time {bonusTime}; " : "save slot NOT readable; ") +
                  $"lanes {LaneText(0)} | {LaneText(1)} | {LaneText(2)} | {LaneText(3)}; item log {LogCountText()}; {timing}");

            bool perm = a0 <= 2 && a1 <= 2 && a2 <= 2 && a0 != a1 && a1 != a2 && a0 != a2;
            if (!perm) { Stop($"the answer {a0}-{a1}-{a2} is not 0, 1, 2 in some order", T("思わぬ値がありました", "unexpected value in the game")); return; }
            if (c.SoloOnly)
            {
                var why = SoloBlocker();
                if (why != null) { Stop("solo only: " + why, T("一人のときだけ動きます", "only works when you are alone (SoloOnly)")); return; }
            }
            if (!slotOk) { Stop("the save slot could not be read", T("セーブデータを読めませんでした", "could not read the save data")); return; }
            // the item log: a round pressed by this plugin has no miss, so its reward is lane rank 3 (bonus 1) or rank 2
            // its jackpot, only when gauge + gain reaches the threshold, adds up to 2 x mult + 8 draws of rank 4..6.
            // cs+0x4A9 and cs+0x440 are not written between here and the payout (only by the payout's end, the resets and the
            // session start).
            int laneId = BI32(OffLanes + (bonus == 1 ? 0 : 1) * 0x18 + 8);
            long n = LogCount();
            int newLane = n >= 0 && n <= LogSlots && LogIds(n).Contains(laneId) ? 0 : 1;
            var jpReach = JackpotReachable(gauge, mode, BU32(OffGainRow), bonus != 0 ? 1 : 0, out var jpNote);
            _roundJp = jpReach;   // 1.1.2, FastTalk: the key that ends this round is written during the camera only when false
            _roundJpNote = jpNote;
            var full = ItemLogBlocker(newLane, mult, jpReach, jpNote, out var logDetail);
            if (full != null)
            {
                Stop(full + ". Cancelling at the first key gives the fuel of this round back; leaving and entering the Steamworks again clears the log",
                     T("もらった品の一覧が残り少ないので止めました。この回は最初のキーで取り消すと燃料が戻ります。蒸気機関を出て入り直してください",
                       "the item log is almost full; cancel this round at its first key to get its fuel back, then leave the Steamworks and enter it again"));
                return;
            }
            Write($"  round {_roundNo}: reward lane id {laneId}; {logDetail}");
            _press = true;   // counted in _runRounds / _totRounds when the first press is written
        }

        // the round left states 7 / 8 (normally state 9 after the third key)
        private void CloseRound(uint st)
        {
            _roundOpen = false;
            byte miss = _blk[OffMiss], hits = _blk[OffHits], bonus = _blk[OffBonus];
            bool ours = _press && _ourMask == 7;   // every key of the round written by this plugin
            _lastRoundOurs = ours;
            if (ours && hits == 3) { _runPerfect++; _totPerfect++; }
            // The payout runs in the update that sets state 10. In state 9 the jackpot flag cs+0x4A0 is still
            // the one from before it (so it is logged in the payout line, in 10..12); from 10 on cs+0x4A9 is already the next
            // round's (the payout sets it at its end), so the reward lane is forecast only in 9.
            string after;
            if (st == 9)
            {
                int lane = miss == 0 && bonus == 1 ? 0 : miss == 0 && hits == 3 ? 1 : (hits == 1 || miss == 0) ? 2 : 3;
                after = $"reward expected from lane {LaneText(lane)}; the payout line follows";
                _payoutRound = _roundNo;
            }
            else if (st >= 10 && st <= 12) after = $"state 9 not seen, payout: {PayoutText()}";
            else after = "payout not seen";
            string who = ours ? "pressed by this plugin"
                       : _ourMask != 0 ? $"partly pressed by this plugin (its keys 0x{_ourMask:X})"
                       : "not pressed by this plugin";
            Write($"ROUND {_roundNo} done (state {st}, {StateName(st)}): {who}; keys pressed " +
                  $"{_blk[OffPressed]}-{_blk[OffPressed + 1]}-{_blk[OffPressed + 2]}, answer {Answer()}, mask 0x{BU32(OffMask):X}, hits {hits}, misses {_blk[OffMisses]}, " +
                  $"score {BI32(OffScore)}; {after}; {(Now - _openAt) * 1000:0} ms / {_frameNo - _openFrame} frames after the round began");
            _press = false;
            _ourMask = 0;
        }

        // ---------- fast mode (1.1.0) ----------
        // FastWaits: the object the six waits were written to, and the value written to each (float bits: the shorter of
        // FastWaitSeconds and the constructor's value). Kept until they are set back or the object no longer holds them;
        // while [sFacility] is 0 it is kept and nothing is written. Tick writes them and RestoreWaits sets them back;
        // OnUnload may run on another thread, so both hold _fwLock.
        private readonly object _fwLock = new();
        private long _fwCs;
        private readonly uint[] _fwVals = new uint[6];
        private bool _fwAway;           // [sFacility] was 0 while the object was kept (its line is written once)
        private long _fwRefusedCs;      // an object whose waits were not the constructor's, and those values: not written
        private string _fwRefusedSig;
        private double _fwSoloAt = -100; // SoloOnly: the time and the result of the last solo check of FastWaits
        private string _fwSoloWhy;

        private string WaitsText()
        {
            var sb = new StringBuilder();
            for (int i = 0; i < WaitBits.Length; i++) sb.Append(i == 0 ? "" : " / ").Append(BF32(OffWaits + i * 4).ToString("0.###"));
            return sb.Append(" s").ToString();
        }

        private static string BitsText(uint[] bits)
        {
            var sb = new StringBuilder();
            for (int i = 0; i < bits.Length; i++) sb.Append(i == 0 ? "" : " / ").Append(BitConverter.UInt32BitsToSingle(bits[i]).ToString("0.###"));
            return sb.Append(" s").ToString();
        }

        // in Tick, after the vtable check: write the six waits once per object while FastWaits is on and the minigame runs
        private void FastWaitsTick(long cs, uint st, double now)
        {
            var c = _config;
            // switched off: set back in OnUpdate; states 0..3, 13, 14: set back in Tick
            if (!c.FastWaits || !_waitsOk || st < 4 || st > 12) return;
            // SoloOnly: written only while solo (checked every 0.5 s); set back while another hunter is there
            if (c.SoloOnly)
            {
                if (now - _fwSoloAt >= 0.5) { _fwSoloAt = now; _fwSoloWhy = SoloBlocker(); }
                if (_fwSoloWhy != null)
                {
                    FastNote("waits:solo", $"FAST waits not used while not solo (SoloOnly): {_fwSoloWhy}");
                    RestoreWaits("solo only: " + _fwSoloWhy);
                    return;
                }
            }
            // 1.1.1: written only while the reward pop-up list is read in this frame (the key that ends a round and the jackpot
            // draws wait for it); set back while it is not
            if (!_popupReadable)
            {
                FastNote("waits:popups", $"FAST waits not used while the reward pop-up list is not read: {_popupWhy ?? "?"}");
                RestoreWaits("the reward pop-up list is not read: " + (_popupWhy ?? "?"));
                return;
            }
            lock (_fwLock)
            {
                if (_fwCs != 0 && _fwCs != cs)
                {
                    Write($"FAST waits: the Steamworks object is now at 0x{cs:X}, not 0x{_fwCs:X}; the old place is not touched again");
                    _fwCs = 0;
                    _fwAway = false;
                }
                if (_fwCs == cs)
                {
                    bool still = true;
                    for (int i = 0; i < WaitBits.Length; i++) if (BU32(OffWaits + i * 4) != _fwVals[i]) still = false;
                    if (still)
                    {
                        if (_fwAway)
                        {
                            _fwAway = false;
                            Write($"FAST waits: the Steamworks object is seen again at 0x{cs:X} and still holds the values written ({WaitsText()}): kept as written (the game did not build it again)");
                        }
                        return;
                    }
                    // the game built the object again (its own values again), or something else changed one: the ones that
                    // still hold the value written are set back, then everything is checked again
                    Write($"FAST waits: cs+0x454 .. 0x468 no longer hold the values written ({WaitsText()}; written {BitsText(_fwVals)}): checked again");
                    RestoreWaits("a value changed");
                    if (!TryReadBytes(cs, _blk, BlockSize)) return;   // read again what RestoreWaits may have written
                }
                var sig = new StringBuilder();
                for (int i = 0; i < WaitBits.Length; i++) sig.Append(BU32(OffWaits + i * 4).ToString("X8"));
                string s = sig.ToString();
                if (_fwRefusedCs == cs && _fwRefusedSig == s) return;
                for (int i = 0; i < WaitBits.Length; i++)
                {
                    if (BU32(OffWaits + i * 4) == WaitBits[i]) continue;
                    _fwRefusedCs = cs;
                    _fwRefusedSig = s;
                    Write($"FAST waits NOT written: cs+0x{OffWaits + i * 4:X} is {BF32(OffWaits + i * 4)} s, not the game's {BitConverter.UInt32BitsToSingle(WaitBits[i])} s " +
                          $"(another mod?); the waits stay as they are ({WaitsText()})");
                    return;
                }
                // each wait: the shorter of FastWaitSeconds and the game's own value, so that no wait gets longer
                float v = c.FastWaitSeconds;
                var vals = new uint[WaitBits.Length];
                for (int i = 0; i < WaitBits.Length; i++)
                    vals[i] = v < BitConverter.UInt32BitsToSingle(WaitBits[i]) ? BitConverter.SingleToUInt32Bits(v) : WaitBits[i];
                int changed = 0;
                for (int i = 0; i < WaitBits.Length; i++)
                {
                    if (vals[i] == WaitBits[i]) continue;   // already the shorter one: not written
                    if (TryWrite(cs + OffWaits + i * 4, vals[i], out var err)) { changed++; continue; }
                    for (int j = 0; j < i; j++) if (vals[j] != WaitBits[j]) TryWrite(cs + OffWaits + j * 4, WaitBits[j], out _);
                    _waitsOk = false;
                    _waitsNote = "a write failed: " + err;
                    Write($"FAST waits: the write of cs+0x{OffWaits + i * 4:X} failed ({err}); the ones before it were set back; FastWaits is not used again in this session");
                    return;
                }
                _fwCs = cs;
                Array.Copy(vals, _fwVals, vals.Length);
                _fwAway = false;
                _run.Waits++;
                _tot.Waits++;
                Write($"FAST waits written: cs+0x454 .. 0x468 at 0x{cs + OffWaits:X} from 0.25 / 0.35 / 0.35 / 0.4 / 0.5 / 0.1 s to {BitsText(vals)} " +
                      $"(each the shorter of {v:0.###} s and the game's value; {changed} of 6 changed), read back (state {st}, {StateName(st)})");
            }
        }

        // set the waits written back to the constructor's values: only on the same object (its address and vtable) and only
        // the waits that still hold the value written. While [sFacility] is 0 or not readable nothing is written and the
        // object is kept: when it is seen again at the same place it is set back (or, in states 4..12 with FastWaits in use,
        // kept as written while it still holds the values written). Otherwise one try, then the object is forgotten.
        private void RestoreWaits(string why)
        {
            lock (_fwLock)
            {
                long cs = _fwCs;
                if (cs == 0) return;
                if (!TryRead(_exe + RvaFacility, out long fac) || fac == 0)
                {
                    if (!_fwAway)
                    {
                        _fwAway = true;
                        Write($"FAST waits not set back yet ({why}): sFacility is 0 or not readable, so nothing is written now; when the Steamworks object is seen " +
                              $"again at 0x{cs:X}, the waits that still hold the values written are set back (when the game builds the object again, it writes its own values)");
                    }
                    return;
                }
                _fwCs = 0;
                _fwAway = false;
                if (fac + CsOffset != cs) { Write($"FAST waits not set back ({why}): the Steamworks object is now at 0x{fac + CsOffset:X}, not 0x{cs:X}; the old place is not touched"); return; }
                if (!TryRead(cs, out long vt) || vt != _exe + RvaSteamVtbl) { Write($"FAST waits not set back ({why}): cs+0 is not the cSteamControl vtable"); return; }
                int back = 0, other = 0, written = 0;
                string err = null;
                for (int i = 0; i < WaitBits.Length; i++)
                {
                    if (_fwVals[i] == WaitBits[i]) continue;   // not changed by this plugin
                    written++;
                    long a = cs + OffWaits + i * 4;
                    if (!TryRead(a, out uint cur) || cur != _fwVals[i]) { other++; continue; }   // not the value written any more: left as it is
                    if (TryWrite(a, WaitBits[i], out var e)) back++;
                    else err = e;
                }
                Write($"FAST waits set back ({why}): {back} of {written} back to the game's 0.25 / 0.35 / 0.35 / 0.4 / 0.5 / 0.1 s" +
                      (other > 0 ? $", {other} no longer held the value written and were left as they are{(other == written ? " (the game built the object again?)" : "")}" : "") +
                      (err != null ? $", a write failed: {err}" : ""));
            }
        }

        // ---------- 1.2.1: quiet rank-6 jackpot draws ----------
        // The jackpot gives each draw's item inside +0x6661B0 (box, money for an overflow, the item log cs+0x18) and only then
        // queues a GUI event whose handler (+0x664D90 -> jmp +0xAD33B0, the only caller) puts the item into the Steamworks
        // screen's list of rewards waiting for a pop-up (count screen+0x3CD8, no size check) and plays its sound. Kind 6 comes
        // only from the jackpot. While _quietOn, a kind-6 entry is not put into that list: no pop-up, no sound, the list does
        // not grow, so JackpotPace does not hold the draws. Everything else calls the game's function as it is.
        public delegate void QueuePopupFn(nint screen, nint item);
        private const long RvaQueuePopup = 0xAD33B0;
        private static readonly byte[] QueuePopupHead = { 0x48, 0x89, 0x5C, 0x24, 0x08, 0x48, 0x89, 0x6C, 0x24, 0x10, 0x48, 0x89, 0x74, 0x24, 0x18, 0x57, 0x41, 0x56, 0x41, 0x57, 0x48, 0x83, 0xEC, 0x30 };
        private Hook<QueuePopupFn> _quietHook;
        private QueuePopupFn _quietFn, _quietOriginal;
        private volatile bool _quietReady, _quietOn;
        private int _quietSkipped;
        private long _quietStamp;
        private volatile bool _quietTimedOut; // OnUpdate's last tick: a plugin muted by a menu mod (OnUpdate not called) does not leave the pop-ups out after 1.5 s
        private string _quietNote = "not set up";

        private void InstallQuietHook()
        {
            try
            {
                if (!_config.QuietRankSixDraws) { _quietNote = "off (QuietRankSixDraws false): nothing hooked"; return; }
                if (!_ready || !_multOk) { _quietNote = "NOT used: " + (!_ready ? _notReady : _multNote); return; }
                var head = new byte[QueuePopupHead.Length];
                if (!TryReadBytes(_exe + RvaQueuePopup, head, head.Length)) { _quietNote = "NOT used: the pop-up list function is not readable"; return; }
                for (int i = 0; i < head.Length; i++)
                    if (head[i] != QueuePopupHead[i])
                    {
                        _quietNote = head[0] == 0xE9 || head[0] == 0xFF
                            ? $"NOT used: another hook sits on the pop-up list function exe+0x{RvaQueuePopup:X} (or this plugin was reloaded while the game runs: restart the game to use QuietRankSixDraws)"
                            : $"NOT used: the start bytes differ at exe+0x{RvaQueuePopup:X}";
                        return;
                    }
                _quietFn = OnQueuePopup;
                var h = Hook.Create(_exe + RvaQueuePopup, _quietFn);
                _quietHook = h;
                if (h != null) _quietOriginal = h.Original;
                if (h == null || !h.IsEnabled || _quietOriginal == null)
                {
                    _quietNote = "NOT used: the hook could not be created";
                    try { h?.Disable(); } catch { }
                    _quietOriginal = null;
                    return;
                }
                _quietReady = true;
                _quietNote = $"usable (hook on exe+0x{RvaQueuePopup:X}; only while on with a multiplier above 10 written by this plugin)";
            }
            catch (Exception e)
            {
                _quietNote = "NOT used: " + e.Message;
                _quietReady = false;
                if (_quietOriginal == null) try { _quietHook?.Disable(); } catch { }
            }
        }

        // game thread (the GUI event queue); never throws into the game
        private void OnQueuePopup(nint screen, nint item)
        {
            try
            {
                if (_quietOn && _config?.Enabled == true && item != 0 && *(int*)(item + 0x10) == 6 && Environment.TickCount64 - System.Threading.Volatile.Read(ref _quietStamp) < 1500)
                {
                    System.Threading.Interlocked.Increment(ref _quietSkipped);
                    return;
                }
            }
            catch { }
            var o = _quietOriginal;
            if (o == null)
            {
                if (_quietTimedOut) return; // only a pop-up is lost: the item was given before
                // the hook can fire before Hook.Create has returned; wait for the original (never expected to take long)
                var sw = Stopwatch.StartNew();
                while ((o = _quietOriginal) == null && sw.ElapsedMilliseconds < 1000) System.Threading.Thread.Sleep(1);
                if (o == null) { _quietTimedOut = true; return; }
            }
            o(screen, item);
        }

        // ---------- FuelMultiplier (1.2.0) ----------
        // When the table may change (both ways, write and set back): only where the game has not yet checked the fuel for
        // the next round and no jackpot is pending: the states 4, 5, 10 and 11 (each checks the fuel and moves to 6 within
        // ONE game update, so a state seen here has not done that yet), 10 and 11 only while cs+0x4A0 == 0 (no jackpot
        // pending: the jackpot reads m when it starts and at every draw), and outside the rounds (0..3, 13, 14, or sFacility
        // 0). Never in 6 (the fuel was checked, StartRound has not paid yet), 7..9 (the round was paid with the old value;
        // its jackpot would draw with the new one, and the item log check of OpenRound counted the old one) or 12. So the
        // fuel check, the payment, the lanes and any jackpot of a round always see the same value.
        private readonly object _multLock = new();   // OnUnload may run on another thread
        private bool _unloaded;
        private bool _multWaitNoted;     // one log line per wait for a state where the table may change
        private int _slotMultIdx = -1;   // slot+0x26A548 (1: the game's x10 fuel choice), read every frame while on
        private int _multWant = GameMult;
        private double _multWantSince;   // FuelMultiplier is written once it has stayed the same for 0.3 s (a dragged slider)

        private static bool MultMayChange(uint st, byte jackpotPending) =>
            st <= 5 || st == 13 || st == 14 || ((st == 10 || st == 11) && jackpotPending == 0);

        // OnUnload may run on a thread-pool thread (hot reload) while the game updates: there only the states where no
        // fuel check can follow within the same game update (outside the rounds)
        private static bool MultQuiet(uint st) => st <= 3 || st == 13 || st == 14;

        // The Steamworks screen's list of the jackpot items (exe+0x57CE20 -> 0x57CF00) adds up to m items of rank 6 and m
        // of rank 4 that are not listed yet into 36 slots (panel+0xB68, 0x18 bytes each, the count at panel+0xEC8) with no
        // size check; the game's 10 stays below (20). So above 18 the multiplier is used only when no reward table has more
        // than 36 different ids of rank 4 and 6 (counted once, from the first frame in the Steamworks); else at most 18.
        private int _multCap;            // 0: not counted yet
        private int MultCap()
        {
            if (_multCap > 0) return _multCap;
            string why = null;
            int most = 0;
            if (!_tablesOk) why = "the reward tables are not readable";
            else
            {
                for (int t = 0; t < 6 && why == null; t++)
                {
                    var ids = PanelIds(t, out var note);
                    if (ids == null) why = note;
                    else most = Math.Max(most, ids.Count);
                }
            }
            if (why == null && most <= 36) { _multCap = MultMax; Write($"FuelMultiplier: up to {MultMax} (the reward tables have at most {most} different ids of rank 4 and 6; the screen's list holds 36)"); }
            else
            {
                _multCap = 18;
                Write($"FuelMultiplier: at most 18 in this session ({why ?? $"a reward table has {most} different ids of rank 4 and 6, more than the 36 slots of the screen's list"})");
            }
            return _multCap;
        }

        // the different ids of rank 4 and 6 in reward table t; empty when the table pointer is 0; null when not readable
        private HashSet<int> PanelIds(int t, out string note)
        {
            note = null;
            var ids = new HashSet<int>();
            if (!TryRead(_exe + RvaTables + t * 8, out long tab)) { note = $"table {t} pointer not readable"; return null; }
            if (tab == 0) return ids;
            if (!Plausible(tab) || !TryRead(tab + 0xB8, out uint count) || !TryRead(tab + 0xC8, out long rows)) { note = $"table {t} not readable"; return null; }
            if (count == 0) return ids;
            if (count > 4096 || !Plausible(rows)) { note = $"table {t}: {count} rows at 0x{rows:X}"; return null; }
            var ptrs = new byte[count * 8];
            if (!TryReadBytes(rows, ptrs, ptrs.Length)) { note = $"table {t} rows not readable"; return null; }
            var row = new byte[8];
            for (int i = 0; i < count; i++)
            {
                long r = BitConverter.ToInt64(ptrs, i * 8);
                if (r == 0) continue;
                if (!Plausible(r) || !TryReadBytes(r + 8, row, 8)) { note = $"table {t} row {i} not readable"; return null; }
                int rank = BitConverter.ToInt32(row, 0), id = BitConverter.ToInt32(row, 4);
                if (rank == 4 || rank == 6) ids.Add(id);
            }
            return ids;
        }

        // FuelMultiplier as used: above 18 only once MultCap allows it (counted in the Steamworks, in MultTick)
        private int MultWant()
        {
            int w = _config?.FuelMultiplier ?? GameMult;
            if (w <= 18) return w;
            return _multCap > 0 ? Math.Min(w, _multCap) : w;
        }

        // the game's multiplier for the choice idx (slot+0x26A548), read from the table now: table[idx < 2 ? idx : 0];
        // 0 when it cannot be read or is not 1..1000 (the callers then do not trust a fuel cost)
        private uint LiveMult(int idx)
        {
            if (!_costOk) return 10u;
            int i = idx < 2 ? idx : 0;
            return TryRead(_exe + RvaFuelTable + i * 4, out uint v) && v >= 1 && v <= MultMax ? v : 0u;
        }

        // Tick (plugin on, a valid cSteamControl in this frame): write FuelMultiplier into the table's second entry
        private void MultTick(long cs, uint st, double now)
        {
            if (TryGetSlot(out long slot, out _, out _) && TryRead(slot + OffMult, out byte mi)) _slotMultIdx = mi;
            if (!_multOk) return;
            if (_config.FuelMultiplier > 18) MultCap();
            int want = MultWant();
            if (want != _multWant) { _multWant = want; _multWantSince = now; }
            lock (_multLock)
            {
                if (_unloaded) return;
                if (!TryRead(_exe + RvaFuelTable + 4, out int cur)) return;
                _multLive = cur;
                if (want == GameMult) return;   // set back in OnUpdate
                if (_multWaitNoted)
                {
                    _multWaitNoted = false;
                    Write($"FuelMultiplier: no longer set back (on again with FuelMultiplier {want})");
                }
                if (cur == want || now - _multWantSince < 0.3) return;
                if (!MultMayChange(st, _blk[OffJackpot])) return;
                if (cur != GameMult && cur != _multWritten)
                {
                    FastNote("mult:other", $"FuelMultiplier not written: the table's second entry is {cur}, not the game's {GameMult} nor a value this plugin wrote (another mod?)");
                    return;
                }
                if (!TryWrite(_exe + RvaFuelTable + 4, want, out var err))
                {
                    _multOk = false;
                    _multNote = "a write failed: " + err;
                    Write($"FuelMultiplier: the write of the table exe+0x{RvaFuelTable + 4:X} failed ({err}); not used again in this session");
                    if (cur == _multWritten && _multWritten != 0 && TryWrite(_exe + RvaFuelTable + 4, GameMult, out _)) { _multWritten = 0; _multLive = GameMult; }
                    return;
                }
                _multWritten = want;
                _multLive = want;
                Write($"MULT written: the fuel multiplier table exe+0x{RvaFuelTable:X} {{1, {cur}}} -> {{1, {want}}} (state {st}, {StateName(st)}; " +
                      $"the game's x10 fuel choice {(_slotMultIdx == 1 ? "is" : _slotMultIdx < 0 ? "is not known to be" : "is NOT")} selected): " +
                      $"the next round {10 * want} fuel and x{want} items, a jackpot {2 * want + 8} draws");
            }
        }

        // set the table's second entry back to the game's 10, only where MultMayChange allows it (else tried again in the
        // next frame from OnUpdate) and only when it still holds the value this plugin wrote. unload: the last chance.
        private void RestoreMult(string why, bool unload = false)
        {
            lock (_multLock)
            {
                if (unload) _unloaded = true;
                if (_multWritten == 0) return;
                if (!TryRead(_exe + RvaFuelTable + 4, out int cur)) { WriteOnce("mult:read", $"FuelMultiplier not set back yet ({why}): the table is not readable"); return; }
                if (cur != _multWritten)
                {
                    Write($"FuelMultiplier not set back ({why}): the table's second entry is {cur}, not {_multWritten} as written; left as it is");
                    _multWritten = 0;
                    _multLive = cur;
                    _multWaitNoted = false;
                    return;
                }
                string wait = null;
                if (!TryRead(_exe + RvaFacility, out long fac)) wait = "sFacility is not readable";
                else if (fac != 0)
                {
                    if (!Plausible(fac) || !TryRead(fac + CsOffset, out long vt) || vt != _exe + RvaSteamVtbl
                        || !TryRead(fac + CsOffset + OffState, out uint st) || !TryRead(fac + CsOffset + OffJackpot, out byte jp))
                        wait = "the Steamworks object is not readable";
                    else if (unload ? !MultQuiet(st) : !MultMayChange(st, jp))
                        wait = $"state {st} ({StateName(st)}{(jp != 0 ? ", a jackpot pending" : "")}): the round in play keeps the multiplier it was paid with";
                }
                if (wait != null)
                {
                    if (unload)
                        Write($"FuelMultiplier NOT set back ({why}): {wait}. The table stays {{1, {cur}}} until this plugin is loaded again " +
                              "(it then sets it back) or the game is closed (the table is not save data)");
                    else if (!_multWaitNoted) { _multWaitNoted = true; Write($"FuelMultiplier set back later ({why}): {wait}"); }
                    return;
                }
                if (!TryWrite(_exe + RvaFuelTable + 4, GameMult, out var err))
                {
                    Write($"FuelMultiplier: the write back to {GameMult} failed ({why}): {err}; not used again in this session");
                    _multOk = false;
                    _multNote = "a write failed: " + err;
                    _multWritten = 0;
                    _multWaitNoted = false;
                    return;
                }
                Write($"MULT set back ({why}): the fuel multiplier table {{1, {cur}}} -> {{1, {GameMult}}}");
                _multWritten = 0;
                _multLive = GameMult;
                _multWaitNoted = false;
            }
        }

        // the GUI event queue of sMhGUI: the number of events not handled yet ([sMhGUI] + 0x8F60); -1 when it is not
        // readable or its start check is not usable
        private long GuiQueueCount()
        {
            if (!_queueOk) return -1;
            if (!TryRead(_exe + RvaMhGui, out long g) || !Plausible(g) || !TryRead(g + OffGuiQueueCount, out long n)) return -1;
            return n;
        }

        // null when the GUI event queue has room for what a key or a fast write leads to (a payout adds about 7 events, a
        // jackpot draw 1), else why not. Without its start check there is no such check, as in 1.0.0 (the fast parts that
        // need it are not used then).
        private string QueueBlocker()
        {
            if (!_queueOk) return null;
            long n = GuiQueueCount();
            if (n < 0) return "the GUI event queue of sMhGUI is not readable";
            if (n > GuiQueueLimit) return $"the GUI event queue holds {n} of {GuiQueueSize} events (the plugin waits while it is above {GuiQueueLimit})";
            return null;
        }

        // one log line per run and place; every frame waited is counted
        private void QueueWait(string part, string s)
        {
            _run.QueueWaits++;
            _tot.QueueWaits++;
            FastNote("queue:" + part, s);
        }

        // before a fast write after the round's last key: the GUI event queue has room (queue), and with SoloOnly the player
        // is still solo (a hunter may have joined since the round's last key write: stop, as before the jackpot movie skip)
        private bool FastMayWrite(string part, bool queue)
        {
            if (queue && QueueBlocker() is string qb) { QueueWait(part, $"  FAST {part} waits: {qb}"); return false; }
            if (_config.SoloOnly && SoloBlocker() is string why)
            {
                Stop($"solo only: {why} (before the fast {part} write)", T("一人のときだけ動きます", "only works when you are alone (SoloOnly)"));
                return false;
            }
            return true;
        }

        // ---------- the reward pop-ups (1.1.1) ----------
        // the Steamworks screen as the game finds it for its events (the lookup of the start event, and the same loop in
        // GiveReward): the first object of sMhGUI's GUI list ([sMhGUI] + 0x278, dword count [sMhGUI] + 0x268) of the class
        // uGUISteam (the game compares the class id, the plugin the vtable)
        private bool FindScreen(out long screen, out string why)
        {
            screen = 0;
            why = null;
            if (!TryRead(_exe + RvaMhGui, out long g) || !Plausible(g)) { why = "sMhGUI is not readable"; return false; }
            if (!TryRead(g + OffGuiListCount, out uint n) || !TryRead(g + OffGuiList, out long list)) { why = "sMhGUI's GUI list is not readable"; return false; }
            if (n == 0) { why = "sMhGUI's GUI list is empty"; return false; }
            if (n > 4096 || !Plausible(list)) { why = $"sMhGUI's GUI list has {n} entries at 0x{list:X}"; return false; }
            int len = (int)n * 8;
            if (_guiList.Length < len) _guiList = new byte[len];
            if (!TryReadBytes(list, _guiList, len)) { why = "sMhGUI's GUI list is not readable"; return false; }
            // the place it was found last time, when it still holds that object with that vtable (the whole list is read
            // again every 64th time, so an earlier screen object would be found as the game finds it)
            if (_screenIdx >= 0 && _screenIdx < (int)n && (++_findCount & 63) != 0)
            {
                long p = BitConverter.ToInt64(_guiList, _screenIdx * 8);
                if (p == _screenAt && TryRead(p, out long vt) && vt == _exe + RvaGuiSteamVtbl) { screen = p; return true; }
            }
            for (int i = 0; i < (int)n; i++)
            {
                long p = BitConverter.ToInt64(_guiList, i * 8);
                if (Plausible(p) && TryRead(p, out long vt) && vt == _exe + RvaGuiSteamVtbl) { screen = _screenAt = p; _screenIdx = i; return true; }
            }
            _screenIdx = -1;
            _screenAt = 0;
            why = "no Steamworks screen in sMhGUI's GUI list";
            return false;
        }

        // null when the screen's list of waiting rewards and its status panel are as the game writes them, else what is not.
        // n: the number of rewards waiting for a pop-up (-1: not read); setUp: the status panel is set up (its owner is the
        // screen and its parts are set); readFailed: a field could not be read (then the list is not read in this frame).
        // The status panel: the constructor writes its vtable and +0x8 .. +0x20 = 0; the screen's open sets the owner +0x8 =
        // the screen, +0x18 and +0x10 (and +0x20) from the screen's layout; the hide changes the flags +0x58 of +0x18 and +0x20
        // and calls their vtables, and writes [+0x10] + 0x173.
        private string CheckScreen(long screen, out long n, out bool setUp, out bool readFailed)
        {
            n = -1;
            setUp = false;
            readFailed = false;
            long sp = screen + OffStatus;
            if (!TryRead(screen + OffPendingCount, out long count) || !TryRead(sp, out long svt) || !TryRead(sp + 8, out long owner)
                || !TryRead(sp + 0x10, out long p10) || !TryRead(sp + 0x18, out long p18) || !TryRead(sp + 0x20, out long p20))
            { readFailed = true; return "the screen's fields are not readable"; }
            n = count;
            if (count < 0 || count > PopupCount) return $"{count} rewards in its list of rewards waiting for a pop-up (the list has room for {PopupCount})";
            if (svt != _exe + RvaStatusVtbl) return $"its status panel (screen + 0x{OffStatus:X}) starts with 0x{svt:X}, not the panel's vtable";
            if (owner == 0) return p10 == 0 && p18 == 0 && p20 == 0 ? null : $"its status panel has no owner but the parts 0x{p10:X} / 0x{p18:X} / 0x{p20:X}";
            if (owner != screen) return $"its status panel's owner is 0x{owner:X}, not the screen";
            if (!Plausible(p10) || !TryRead(p10 + 0x173, out byte _)) return $"its status panel's part +0x10 is 0x{p10:X}";
            if (!GuiPart(p18)) return $"its status panel's part +0x18 is 0x{p18:X}";
            if (!GuiPart(p20)) return $"its status panel's part +0x20 is 0x{p20:X}";
            setUp = true;
            return null;
        }

        // 0, or a GUI object: its vtable is in the game's image and its flags +0x58 are readable
        private bool GuiPart(long p) =>
            p == 0 || (Plausible(p) && TryRead(p, out long vt) && vt >= _exe && vt < _exe + _imageSize && TryRead(p + 0x58, out uint _));

        // every frame in Tick, in the states 4..12: find the screen, read its list of waiting rewards and check its status
        // panel. false: the screen's data is not as the game writes it, or too many rewards wait: the plugin stopped.
        private bool PopupTick(long cs, uint st)
        {
            _popupReadable = false;
            _screenSetUp = false;
            _popupCount = -1;
            _screen = 0;
            if (!_popupOk) { _popupWhy = "its start check is not usable"; return true; }
            if (st < 4 || st > 12) { _popupWhy = $"state {st}"; return true; }
            if (!FindScreen(out long screen, out var why)) { _popupWhy = why; return true; }
            _screen = screen;
            var bad = CheckScreen(screen, out long n, out bool setUp, out bool readFailed);
            if (readFailed) { _popupWhy = bad; return true; }
            // what was found once stays: the same screen object is not used again (the fields after the list may be damaged)
            if (bad == null && screen == _damagedScreen) bad = $"earlier: {_damageWhy}";
            else if (bad != null && screen != _damagedScreen) { _damagedScreen = screen; _damageWhy = bad; }
            if (bad != null)
            {
                string what = $"the Steamworks screen's data is not as the game writes it: {bad} (screen 0x{screen:X})";
                try { Log.Warn($"[SteamAutoPress] {what}; starting another run may crash the game"); } catch { }
                Stop($"{what}; no restart. Starting another run (the start key, or the game going on by itself) may crash the game",
                     T("蒸気機関の画面の中身が壊れているおそれがあります。次の回を始めると、ゲームが落ちることがあります",
                       "the Steamworks screen data may be damaged; starting another run may crash the game"), 30);
                return false;
            }
            _popupReadable = true;
            _screenSetUp = setUp;
            _popupCount = n;
            _popupWhy = null;
            if (n > _popupMaxPace) _popupMaxPace = n;
            if (st == 12 && n > _popupMaxJp) _popupMaxJp = n;
            if (_screenLogged != screen)
            {
                _screenLogged = screen;
                bool same = TryRead(cs + OffGuiObj, out long gui) && gui == screen;
                Write($"POPUPS: the Steamworks screen at 0x{screen:X} ({(same ? "the object cs+0x7D0" : "NOT the object cs+0x7D0")}): {n} of {PopupCount} rewards wait for a pop-up, " +
                      $"its status panel {(setUp ? "set up and as expected" : "not set up yet")} (state {st}); the key that ends a round waits while more than {_config.RewardPopupLimit} wait");
            }
            if (n > PopupStopAt)
            {
                Stop($"{n} rewards wait for a pop-up on the Steamworks screen (the plugin stops above {PopupStopAt}; the screen's list has room for {PopupCount} and the game does not check it)",
                     T("品の知らせが画面に詰まってきたので止めました", "reward pop-ups are piling up on the screen"));
                return false;
            }
            return true;
        }

        // null when the key that ends a round may be written: at most RewardPopupLimit rewards wait for a pop-up, or the list is
        // not read (no start check, or not in this frame: then FastWaits is not used and the game's own waits pace the rounds)
        private string PopupBlocker()
        {
            if (!_popupReadable) return null;
            int k = _config.RewardPopupLimit;
            return _popupCount <= k ? null : $"{_popupCount} rewards wait for a pop-up on the Steamworks screen (the plugin waits while more than {k} wait)";
        }

        // one log line per run; every frame waited is counted
        private void PopupWait(string s)
        {
            _run.KeyWaits++;
            _tot.KeyWaits++;
            FastNote("popups:key", s);
        }

        // ---------- FastPopups (1.1.2) ----------
        // the screen whose pop-up times were written and the values written; kept until they are set back or the screen is
        // gone. FastPopupsTick writes them, RestorePopups sets them back; OnUnload may run on another thread, so both hold
        // _fpLock.
        private readonly object _fpLock = new();
        private long _fpScreen;
        private uint _fpBits, _fpHighBits;
        private bool _fpAway;            // the screen was not in sMhGUI's GUI list when they were to be set back
        private double _fpAwayAt = -100;
        private long _fpRefused;         // a screen whose pop-ups were not as the game builds them: not written
        private double _fpCheckAt = -100, _fpSoloAt = -100;
        private string _fpSoloWhy;
        private readonly double[] _fpFadeSince = Enumerable.Repeat(double.NaN, PopupCount).ToArray();   // NaN: the pop-up is not fading
        private readonly byte[] _fpBlk = new byte[PopupCount * PopupSize];

        // FastPopups is used: the plugin is on, FastPopups is set and its start check passed, and FastWaits or FastJackpot is
        // in use (with the game's own waits the rounds are slower than the pop-ups)
        private bool FastPopupsInUse()
        {
            var c = _config;
            return c != null && c.Enabled && c.FastPopups && _fastPopupsOk && ((c.FastWaits && _waitsOk) || (c.FastJackpot && _jackpotOk));
        }

        // in Tick, after PopupTick: write the pop-up times once per screen while FastPopups is in use in the states 4..12, then
        // check them 4 times a second (still as written, no pop-up fading for longer than FadeStuckSeconds)
        private void FastPopupsTick(uint st, double now)
        {
            var c = _config;
            if (!FastPopupsInUse()) { if (_fpScreen != 0) RestorePopups("FastPopups is not in use"); return; }
            if (st < 4 || st > 12 || !_popupReadable || _screen == 0) return;   // leaving: set back in Tick; not read in this frame: kept
            if (c.SoloOnly)
            {
                if (now - _fpSoloAt >= 0.5) { _fpSoloAt = now; _fpSoloWhy = SoloBlocker(); }
                if (_fpSoloWhy != null)
                {
                    FastNote("popups:solo", $"FAST popups not used while not solo (SoloOnly): {_fpSoloWhy}");
                    RestorePopups("solo only: " + _fpSoloWhy);
                    return;
                }
            }
            uint want = BitConverter.SingleToUInt32Bits(c.PopupSeconds), wantHigh = BitConverter.SingleToUInt32Bits(c.PopupSeconds * 0.5f);
            if (want == ShowBits && wantHigh == ShowHighBits) { FastNote("popups:same", $"FAST popups: PopupSeconds {c.PopupSeconds:0.###} is the game's own time, nothing to write"); return; }
            long screen = _screen;
            lock (_fpLock)
            {
                if (_fpScreen != 0 && _fpScreen != screen)
                {
                    Write($"FAST popups: the Steamworks screen is now at 0x{screen:X}, not 0x{_fpScreen:X}; the old one is not touched again");
                    _fpScreen = 0;
                    _fpAway = false;
                }
                if (_fpScreen == screen)
                {
                    if (_fpAway)
                    {
                        _fpAway = false;
                        Write($"FAST popups: the screen at 0x{screen:X} is seen again; its pop-up times are checked as written");
                    }
                    if (now - _fpCheckAt < 0.25) return;
                    _fpCheckAt = now;
                    if (!TryReadBytes(screen + OffPopups, _fpBlk, _fpBlk.Length)) return;
                    bool still = _fpBits == want && _fpHighBits == wantHigh;
                    for (int i = 0; i < PopupCount && still; i++)
                        still = BitConverter.ToUInt32(_fpBlk, i * PopupSize + OffShow) == _fpBits && BitConverter.ToUInt32(_fpBlk, i * PopupSize + OffShowHigh) == _fpHighBits;
                    if (!still)
                    {
                        Write("FAST popups: the pop-up times no longer hold the values written: set back, then checked again");
                        RestorePopupsLocked("a value changed", true);
                        return;   // written again in a later frame, after the checks
                    }
                    // the fade watchdog: a pop-up that keeps fading (its length is not known, but far shorter is expected) would not
                    // come free again
                    for (int i = 0; i < PopupCount; i++)
                    {
                        if (BitConverter.ToUInt32(_fpBlk, i * PopupSize + OffPopState) != 3) { _fpFadeSince[i] = double.NaN; continue; }
                        if (double.IsNaN(_fpFadeSince[i])) { _fpFadeSince[i] = now; continue; }
                        if (now - _fpFadeSince[i] <= FadeStuckSeconds) continue;
                        _fastPopupsOk = false;
                        _fastPopupsNote = $"pop-up {i} kept fading for more than {FadeStuckSeconds:0} s (a fade is expected to be far shorter)";
                        Write($"FAST popups: {_fastPopupsNote}; FastPopups is not used again in this session");
                        RestorePopupsLocked(_fastPopupsNote, true);
                        return;
                    }
                    return;
                }
                if (_fpRefused == screen) return;
                // every pop-up as the screen's constructor builds it, with the game's 10 s / 5 s
                if (!TryReadBytes(screen + OffPopups, _fpBlk, _fpBlk.Length)) return;
                for (int i = 0; i < PopupCount; i++)
                {
                    int o = i * PopupSize;
                    long vt = BitConverter.ToInt64(_fpBlk, o), tw = BitConverter.ToInt64(_fpBlk, o + OffTween), ease = BitConverter.ToInt64(_fpBlk, o + OffEase);
                    uint show = BitConverter.ToUInt32(_fpBlk, o + OffShow), high = BitConverter.ToUInt32(_fpBlk, o + OffShowHigh), ps = BitConverter.ToUInt32(_fpBlk, o + OffPopState);
                    string bad = vt != _exe + RvaPopupVtbl || tw != _exe + RvaTweenVtbl || ease != _exe + RvaTweenEase || ps > 4
                                     ? $"is not as the game builds it (vtable 0x{vt:X}, slide 0x{tw:X} / 0x{ease:X}, state {ps})"
                               : show != ShowBits || high != ShowHighBits
                                     ? $"is shown for {BitConverter.UInt32BitsToSingle(show)} / {BitConverter.UInt32BitsToSingle(high)} s, not the game's 10 / 5 s (another mod?)"
                               : null;
                    if (bad == null) continue;
                    _fpRefused = screen;
                    Write($"FAST popups NOT written: pop-up {i} of the screen at 0x{screen:X} {bad}; the pop-ups stay as they are");
                    return;
                }
                for (int i = 0; i < PopupCount; i++)
                {
                    long a = screen + OffPopups + i * PopupSize;
                    if (TryWrite(a + OffShow, want, out var err) && TryWrite(a + OffShowHigh, wantHigh, out err)) continue;
                    int back = 0;
                    for (int j = 0; j <= i; j++)
                    {
                        long b = screen + OffPopups + j * PopupSize;
                        if (TryRead(b + OffShow, out uint v1) && v1 == want && TryWrite(b + OffShow, ShowBits, out _)) back++;
                        if (TryRead(b + OffShowHigh, out uint v2) && v2 == wantHigh && TryWrite(b + OffShowHigh, ShowHighBits, out _)) back++;
                    }
                    _fastPopupsOk = false;
                    _fastPopupsNote = "a write failed: " + err;
                    Write($"FAST popups: the write to pop-up {i} failed ({err}); {back} values written were set back; FastPopups is not used again in this session");
                    return;
                }
                _fpScreen = screen;
                _fpBits = want;
                _fpHighBits = wantHigh;
                _fpAway = false;
                _fpCheckAt = now;
                Array.Fill(_fpFadeSince, double.NaN);
                _run.Popups++;
                _tot.Popups++;
                Write($"FAST popups written: the 19 pop-ups of the screen at 0x{screen:X} show a new reward for {c.PopupSeconds:0.###} s (ranks 0..3) and " +
                      $"{c.PopupSeconds * 0.5f:0.###} s (ranks 4..6) instead of 10 / 5 s, read back (state {st}, {StateName(st)}); pop-ups shown already keep their time");
            }
        }

        // set the pop-up times back to the game's 10 s / 5 s: only on the same screen object while it is in sMhGUI's GUI list
        // with the uGUISteam vtable, only on pop-ups that still have the pop-up vtable, and only the values still as written.
        // While the screen is not in the list nothing is written and it is kept (tried again every 0.5 s, or at once with
        // force); another object at its place in the list makes the plugin forget it without touching it.
        private void RestorePopups(string why, bool force = false)
        {
            lock (_fpLock) RestorePopupsLocked(why, force);
        }

        private void RestorePopupsLocked(string why, bool force)
        {
            long screen = _fpScreen;
            if (screen == 0) return;
            double now = Now;
            if (_fpAway && !force && now - _fpAwayAt < 0.5) return;
            int where = ScreenInList(screen, out var whereText);
            if (where == 2)
            {
                _fpScreen = 0;
                _fpAway = false;
                Write($"FAST popups not set back ({why}): {whereText}; the old screen is forgotten and not touched");
                return;
            }
            if (where != 0)
            {
                _fpAwayAt = now;
                if (!_fpAway)
                {
                    _fpAway = true;
                    Write($"FAST popups not set back yet ({why}): {whereText}; tried again every 0.5 s (when the game builds the screen again, it writes its own 10 / 5 s)");
                }
                return;
            }
            _fpScreen = 0;
            _fpAway = false;
            int back = 0, other = 0;
            string err = null;
            for (int i = 0; i < PopupCount; i++)
            {
                long a = screen + OffPopups + i * PopupSize;
                if (!TryRead(a, out long vt) || vt != _exe + RvaPopupVtbl) { other += 2; continue; }
                if (TryRead(a + OffShow, out uint v1) && v1 == _fpBits) { if (TryWrite(a + OffShow, ShowBits, out var e1)) back++; else err = e1; }
                else other++;
                if (TryRead(a + OffShowHigh, out uint v2) && v2 == _fpHighBits) { if (TryWrite(a + OffShowHigh, ShowHighBits, out var e2)) back++; else err = e2; }
                else other++;
            }
            Write($"FAST popups set back ({why}): {back} of {PopupCount * 2} back to the game's 10 / 5 s" +
                  (other > 0 ? $", {other} no longer held the value written and were left as they are" : "") +
                  (err != null ? $", a write failed: {err}" : ""));
        }

        // 0: the object is in sMhGUI's GUI list with the uGUISteam vtable; 1: it is not in the list (or the list is not
        // readable); 2: another object is at its place in the list (reads only, any thread)
        private int ScreenInList(long screen, out string why)
        {
            why = null;
            if (!TryRead(_exe + RvaMhGui, out long g) || !Plausible(g)) { why = "sMhGUI is not readable"; return 1; }
            if (!TryRead(g + OffGuiListCount, out uint n) || !TryRead(g + OffGuiList, out long list) || n == 0 || n > 4096 || !Plausible(list))
            { why = "sMhGUI's GUI list is not readable"; return 1; }
            var buf = new byte[n * 8];
            if (!TryReadBytes(list, buf, buf.Length)) { why = "sMhGUI's GUI list is not readable"; return 1; }
            for (int i = 0; i < (int)n; i++)
            {
                if (BitConverter.ToInt64(buf, i * 8) != screen) continue;
                if (TryRead(screen, out long vt) && vt == _exe + RvaGuiSteamVtbl) return 0;
                why = $"the object at 0x{screen:X} in sMhGUI's GUI list is no longer the Steamworks screen";
                return 2;
            }
            why = "the screen is not in sMhGUI's GUI list";
            return 1;
        }

        // ---------- EvenRounds (1.1.2) ----------
        // the key that ends a round at most once every (the time a new pop-up is shown + 0.15 s) / 19, two in a row after a
        // pause (a bucket of 2). The time is read from the screen's first pop-up (+0x8: the game's 10 s, or PopupSeconds);
        // reads only. With FastWaits in use only (the game's own waits are slower than this).
        private double _evenTokens = 2, _evenAt;

        private string EvenBlocker(double now)
        {
            var c = _config;
            if (!c.EvenRounds || !(c.FastWaits && _waitsOk) || !_popupReadable || _screen == 0) { _evenAt = 0; return null; }
            if (!TryRead(_screen + OffPopups + OffShow, out float show) || !(show >= 0f && show <= 10f)) { _evenAt = 0; return null; }
            double gap = (show + 0.15) / PopupCount;
            if (_evenAt > 0) _evenTokens = Math.Min(2.0, _evenTokens + (now - _evenAt) / gap);
            _evenAt = now;
            return _evenTokens >= 1.0 ? null : $"the rounds are spread out evenly: one every {gap:0.000} s (a new reward pop-up is shown for {show:0.###} s, {PopupCount} at a time)";
        }

        private void EvenWait(string s)
        {
            _run.EvenWaits++;
            _tot.EvenWaits++;
            FastNote("even:key", s);
        }

        // ---------- FastTalk (1.1.2) ----------
        // the last time a bonus-time change (events 1 and 5) was seen in state 4 (-1: none since switching on), the event of
        // the last state 4 frame, a count of such changes (for the log), since when the screen takes no input (-1: it does)
        // and the keys written meanwhile
        private double _bonusStartAt = -1;
        private int _lastEvent4, _bonusSeq, _talkKeysInShut;
        private double _guiShutSince = -1;
        // the jackpot forecast of the open round (JackpotReachable, worked out when the round began; null: not known) and its
        // note, and the last round whose key that ends it waited for the camera for that reason (counted once per round)
        private bool? _roundJp;
        private string _roundJpNote;
        private int _talkJpRound = -1;

        // the master hunter, as the game finds it: in sPlayer's 24 slots (sPlayer + 0x48 + i * 0x740: the id, two dwords of
        // which at least one is >= 0, the hunter at +0x10) the one whose id is [sPlayer + 0xAE40]; 0 when there is none or it
        // is not alive (its byte +0xC & 0xE), -1 when a read fails
        private long MasterHunter()
        {
            if (!TryRead(_exe + RvaPlayerMgr, out long sp) || !Plausible(sp) || !TryRead(sp + 0xAE40, out long me)) return -1;
            for (int i = 0; i < 24; i++)
            {
                long s = sp + 0x48 + i * 0x740L;
                if (!TryRead(s, out long id) || !TryRead(s + 8, out int a) || !TryRead(s + 0xC, out int b)) return -1;
                if ((a < 0 && b < 0) || id != me) continue;
                if (!TryRead(s + 0x10, out long p)) return -1;
                if (p == 0) return 0;
                if (!Plausible(p) || !TryRead(p + 0xC, out byte fl)) return -1;
                return (fl & 0xE) != 0 ? p : 0;
            }
            return 0;
        }

        // the game's camera check: true while the master hunter's camera (controller [hunter + 0x12608], camera +0x1390,
        // alive) plays (+0x1E9), has time left (+0x13B8 >= 0) or blends back (+0x13C0 > 0); null when a read fails
        private bool? HunterCamera(out string text)
        {
            text = null;
            long h = MasterHunter();
            if (h < 0) return null;
            if (h == 0) return false;
            if (!TryRead(h + OffHunterCam, out long ctl)) return null;
            if (ctl == 0) return false;
            if (!Plausible(ctl) || !TryRead(ctl + OffCamObj, out long cam)) return null;
            if (cam == 0) return false;
            if (!Plausible(cam) || !TryRead(cam + 0xC, out byte alive)) return null;
            if ((alive & 0xE) == 0) return false;
            if (!TryRead(cam + OffCamPlaying, out byte playing) || !TryRead(ctl + OffCamLeft, out float left) || !TryRead(ctl + OffCamBack, out float back)) return null;
            if (playing == 0 && left < 0f && back <= 0f) return false;   // as the game compares (a NaN counts as playing)
            text = $"the hunter's camera plays ({(left >= 0f ? $"{left:0.00} s left" : "ending")}{(back > 0f ? $", blend back {back:0.00} s" : "")}{(playing != 0 ? ", playing" : "")})";
            return true;
        }

        // the focus gives a GUI the input when its priority is the focus level or its accept list (dwords, at most 8) holds it
        private static bool AcceptsLevel(long scr, int prio, int level)
        {
            if (prio == level) return true;
            if (!TryRead(scr + OffGuiAcceptCount, out long n) || n < 0 || n > 8) return false;
            for (int i = 0; i < n; i++) if (TryRead(scr + OffGuiAccept + i * 4, out int v) && v == level) return true;
            return false;
        }

        // why the Steamworks screen takes no input, read as the game decides it (reads only): the GUI suppression (unless the
        // screen's +0x2298 bit 10 is set: the hunter's camera, which shuts the input only with +0x2298 bit 25; the stage
        // +0x58 > 1; sMhGUI +0x14792; an NPC talk or scene; the stage +0xF8 / +0x228 / +0x3B8 / +0x49C / +0x444; sMhGUI
        // +0x1479B; then always: +0x2298 bit 11 with [game state + 0xD2EE], bit 16 with sMhGUI +0x146C9, the hide masks,
        // +0x229C bit 5 with the stage +0x228, bit 9 (not followed: counted as a reason), bit 14 with the jackpot movie), the
        // screen's own gate bit (+0x229C bit 10), the screen open (state 2, +0x2298 bits 0 and 3) and the focus.
        // cameraOnly: the hunter's camera is the only reason.
        private List<string> ShutCauses(long scr, out bool cameraOnly)
        {
            cameraOnly = false;
            var c = new List<string>();
            if (!TryRead(scr + OffGuiFlags, out uint f) || !TryRead(scr + OffGuiFlags2, out uint f2) || !TryRead(scr + OffGuiPrio, out int prio)
                || !TryRead(scr + OffGuiState, out int gst) || !TryRead(scr + OffGuiHideMask, out ulong mask)
                || !TryRead(_exe + RvaMhGui, out long mh) || !Plausible(mh) || !TryRead(mh + OffMhGuiFocus, out int level)
                || !TryRead(mh + OffMhGuiHideMask, out ulong hide) || !TryRead(mh + 0x14792, out byte m92) || !TryRead(mh + 0x1479B, out byte m9b)
                || !TryRead(mh + 0x146C9, out byte mc9) || !TryRead(_exe + RvaStage, out long stg) || !Plausible(stg)
                || !TryRead(stg + 0x58, out uint s58) || !TryRead(stg + 0xF8, out int sF8) || !TryRead(stg + 0x228, out int s228)
                || !TryRead(stg + 0x3B8, out int s3B8) || !TryRead(stg + 0x49C, out int s49C) || !TryRead(stg + 0x444, out int s444)
                || !TryRead(stg + 0x3E4, out int s3E4))
            { c.Add("(the screen, sMhGUI or the stage is not readable)"); return c; }
            bool cam = false;
            if ((f & 0x400) == 0)
            {
                var hc = HunterCamera(out var camText);
                if (hc == null) c.Add("the hunter's camera is not readable");
                else if (hc == true)
                {
                    if ((f & 0x2000000) != 0) { cam = true; c.Add(camText); }
                    else c.Add(camText + ", but the screen's flag 0x2000000 is clear (the camera alone would not shut its input)");
                }
                if (s58 > 1) c.Add($"stage+0x58 = {s58}");
                if (m92 != 0) c.Add($"sMhGUI+0x14792 = {m92}");
                if (!TryRead(_exe + RvaNpcMgr, out long npc) || !Plausible(npc) || !TryRead(npc + 0xC6C, out int t0) || !TryRead(npc + 0xCB8, out int t1)
                    || !TryRead(npc + 0xCD8, out int t2))
                    c.Add("the NPC manager is not readable");
                else if (t0 != 0 || t1 >= 0 || t2 >= 0) c.Add($"an NPC talk or scene ({t0}, {t1}, {t2})");
                if (sF8 != 0) c.Add($"stage+0xF8 = {sF8}");
                if (s228 != 0) c.Add($"stage+0x228 = {s228}");
                if (s3B8 != 0) c.Add($"stage+0x3B8 = {s3B8}");
                if (s49C != 0) c.Add($"stage+0x49C = {s49C}");
                if (s444 != 0) c.Add($"stage+0x444 = {s444}");
                if (m9b != 0) c.Add($"sMhGUI+0x1479B = {m9b}");
            }
            if ((f & 0x800) != 0)
            {
                if (!TryRead(_exe + RvaGameState, out long gs) || !Plausible(gs) || !TryRead(gs + 0xD2EE, out byte d2ee)) c.Add("the screen's flag 0x800 (its check is not readable)");
                else if (d2ee != 0) c.Add("the screen's flag 0x800 with [game state + 0xD2EE]");
            }
            if ((f & 0x10000) != 0 && mc9 != 0) c.Add($"sMhGUI+0x146C9 = {mc9}");
            if (((uint)hide & (uint)mask) != 0 || ((uint)(hide >> 32) & (uint)(mask >> 32)) != 0) c.Add($"the GUI hide mask 0x{hide:X} & the screen's 0x{mask:X}");
            if ((f2 & 0x20) != 0 && s228 != 0) c.Add("the screen's flag 0x20 of +0x229C with stage+0x228");
            if ((f2 & 0x200) != 0) c.Add("the screen's flag 0x200 of +0x229C (not followed)");
            if ((f2 & 0x4000) != 0 && s3E4 != 0) c.Add("the jackpot movie");
            if ((f2 & 0x400) != 0) c.Add("the screen's flag 0x400 of +0x229C");
            if (gst != 2 || (f & 1) == 0 || (f & 8) == 0) c.Add($"the screen is not open (GUI state {gst}, flags 0x{f:X})");
            if (level == 0 || !AcceptsLevel(scr, prio, level)) c.Add($"another GUI has the input (focus level {level}, the screen's priority {prio})");
            cameraOnly = cam && c.Count == 1;
            return c;
        }

        // the screen takes no input (GuiOpen failed): log why, once per round and step (the reasons as the game decides them,
        // when FastTalk's start check passed), and with FastTalk tell whether the key is written all the same: only within
        // TalkWindowSeconds of a bonus-time change and only while the hunter's camera is the only reason; the key that ends
        // the round (step 2) only when the round cannot reach a jackpot (_roundJp false). true: write the key.
        private bool GuiShut(long cs, byte step, double now, string gw)
        {
            if (_guiShutSince < 0) _guiShutSince = now;
            string cw = "";
            bool camOnly = false;
            if (_talkOk && TryRead(cs + OffGuiObj, out long scr) && Plausible(scr))
            {
                var causes = ShutCauses(scr, out camOnly);
                cw = causes.Count > 0 ? ": " + string.Join("; ", causes) : ": no reason found";
            }
            var c = _config;
            bool window = _bonusStartAt >= 0 && now - _bonusStartAt <= TalkWindowSeconds;
            if (!(c.FastTalk && _talkOk && camOnly && window))
            {
                string note = c.FastTalk && _talkOk && camOnly ? $" (FastTalk: not within {TalkWindowSeconds:0} s of a bonus-time change)" : "";
                WriteOnce($"gui:{_roundNo}:{step}", $"round {_roundNo} step {step}: waiting, {gw}{cw}{note}");
                return false;
            }
            // the key that ends a round that could reach a jackpot waits for the camera to end (the game never starts a
            // jackpot, its movie or its end while that camera plays)
            if (step == 2 && _roundJp != false)
            {
                if (_talkJpRound != _roundNo)
                {
                    _talkJpRound = _roundNo;
                    _run.TalkJpWaits++;
                    _tot.TalkJpWaits++;
                }
                WriteOnce($"talkjp:{_roundNo}", $"round {_roundNo} step 2: {gw}{cw}; FastTalk: the key that ends the round waits for the camera to end, " +
                          $"this round {(_roundJp == true ? "can reach a jackpot" : "might reach a jackpot")} ({_roundJpNote ?? "no forecast"})");
                return false;
            }
            WriteOnce($"talk:{_bonusSeq}", $"round {_roundNo} step {step}: {gw}{cw}; FastTalk: the keys are written all the same while only that camera shuts the input " +
                      $"({(now - _bonusStartAt) * 1000:0} ms after the bonus-time change was last seen; the key step reads cs+0x483 without the GUI gate)");
            return true;
        }

        // states 10 and 11 after a round this plugin pressed; state 12 (the jackpot's draws) after any round while the plugin
        // is on (the hold), the short draw wait only after a round this plugin pressed
        private void FastAfterResult(long cs, uint st, double now)
        {
            var c = _config;
            if (!c.Enabled) return;
            if (st == 12) { JackpotPace(cs, now); return; }
            if (!_lastRoundOurs) return;
            if (st == 10 && c.FastResult && _resultOk) FastResult(cs);
            else if (st == 11 && c.FastJackpot && _jackpotOk) FastPhase11(cs);
        }

        // FastResult: the three lane animations of the result to their end (time = length; the length is not written)
        private void FastResult(long cs)
        {
            bool any = false;
            for (int k = 0; k < 3; k++)
            {
                int o = OffLaneAnims + k * LaneSize;
                long lvt = BitConverter.ToInt64(_blk, o);
                float t = BF32(o + 0x2C), len = BF32(o + 0x30);
                if (lvt != _exe + RvaLaneVtbl) { FastNote("result:vtable", $"  FAST result not used: lane {k} (cs+0x{o:X}) has the vtable 0x{lvt:X}, not the lane animation's"); return; }
                if (!(len > 0f && len <= 1f) || !(t >= 0f)) { FastNote("result:values", $"  FAST result not used: lane {k} has time {t} and length {len} (expected 0 < length <= 1 s)"); return; }
                if (t < len) any = true;
            }
            if (!any || !FastMayWrite("result", true)) return;
            var done = new StringBuilder();
            for (int k = 0; k < 3; k++)
            {
                int o = OffLaneAnims + k * LaneSize;
                float t = BF32(o + 0x2C), len = BF32(o + 0x30);
                if (!(t < len)) continue;
                if (!TryWrite(cs + o + 0x2C, len, out var err)) { Stop("fast result write failed: " + err, T("書き込みに失敗しました", "a memory write failed")); return; }
                done.Append(done.Length == 0 ? "" : ", ").Append($"lane {k} {t:0.000} -> {len:0.000} s");
            }
            if (done.Length == 0) return;
            _run.Results++;
            _tot.Results++;
            Write($"  FAST result: lane animations set to their end ({done})");
        }

        // FastJackpot: the 1 s of state 11 to 0 (the game then goes to the next state and runs the mode change as usual)
        private void FastPhase11(long cs)
        {
            float t = BF32(OffPhaseTimer);
            if (!(t > 0f)) return;
            if (!(t <= 1f)) { FastNote("p11", $"  FAST state 11 not used: cs+0x474 is {t} s, not 0 .. 1 s"); return; }
            if (!FastMayWrite("state 11", true)) return;
            if (!TryWrite(cs + OffPhaseTimer, 0f, out var err)) { Stop("fast state 11 write failed: " + err, T("書き込みに失敗しました", "a memory write failed")); return; }
            _run.Phase11++;
            _tot.Phase11++;
            Write($"  FAST state 11: cs+0x474 {t:0.000} -> 0 s (then state {BU32(OffNextState)}; jackpot pending {_blk[OffJackpot]}, bonus type rolled {BI32(OffBonusType)}, event {BI32(OffEvent)})");
        }

        // the jackpot's draw step (cs+0x490 == 2). 1.1.1, the hold: with FastWaits or FastJackpot in use, while more than
        // RewardPopupLimit rewards wait for a pop-up, the wait to the next draw (cs+0x494) is kept at the game's own 0.4 s
        // (written back each frame it is below that, so the game does not draw in its next update; once at most that many
        // wait, the game counts it down from there). FastJackpot: while at most that many wait, after a round this plugin
        // pressed, the wait to the next draw is set to FastDrawSeconds (as 1.1.0). Without the pop-up list (its start check,
        // or not read in this frame) neither is used: the game's own 0.4 s.
        private void JackpotPace(long cs, double now)
        {
            var c = _config;
            bool hold = _holdOk && ((c.FastWaits && _waitsOk) || (c.FastJackpot && _jackpotOk));
            bool shorten = c.FastJackpot && _jackpotOk && _popupOk && _lastRoundOurs;
            if (!hold && !shorten) return;
            if (BI32(OffJpStep) != 2) { _holdSince = 0; return; }
            float w = BF32(OffDrawWait), d = c.FastDrawSeconds;
            int left = BI32(OffJpLeft);
            if (left <= 0) { _holdSince = 0; return; }
            if (!(w <= 0.4f) || left > 2 * MultMax + 8)   // 1.2.0: up to 2008 draws (FuelMultiplier 1000)
            {
                FastNote("draws", $"  FAST jackpot draws not used: cs+0x494 is {w} s (the game writes 0.4), draws left {left}");
                _holdSince = 0;
                return;
            }
            if (!_popupReadable)
            {
                FastNote("draws:popups", $"  FAST jackpot: the reward pop-up list is not read ({_popupWhy ?? "?"}): no hold and no short draw wait (the game's own 0.4 s)");
                _holdSince = 0;
                return;
            }
            int k = c.RewardPopupLimit;
            if (_popupCount > k)
            {
                if (!hold) return;   // the short draw wait is not used while more than k rewards wait
                if (_holdSince == 0) _holdSince = now;
                if (now - _holdSince > HoldMaxSeconds)
                {
                    Stop($"the jackpot's next draw was held for {HoldMaxSeconds:0} s and {_popupCount} rewards still wait for a pop-up (the screen does not take them?); " +
                         "the game goes on with its own 0.4 s",
                         T("大当たりで品の知らせの空きを 30 秒待っても空きませんでした", "the reward pop-ups did not clear in 30 s during the jackpot"));
                    return;
                }
                bool first = _jpHolds == 0;
                _jpHolds++;
                _run.Holds++;
                _tot.Holds++;
                if (first)
                    Write($"  HOLD jackpot: {_popupCount} rewards wait for a pop-up (more than {k}): the wait to the next draw is kept at the game's 0.4 s until at most {k} wait " +
                          $"(now {w:0.000} s, draws left {left})");
                if (!(w < 0.4f)) return;   // already the game's 0.4 s: the game cannot draw in its next update
                if (!FastMayWrite("jackpot hold", false)) return;
                if (!TryWrite(cs + OffDrawWait, BitConverter.UInt32BitsToSingle(DrawWaitBits), out var herr))
                { Stop("jackpot hold write failed: " + herr, T("書き込みに失敗しました", "a memory write failed")); return; }
                return;
            }
            _holdSince = 0;
            if (!shorten || !(w > d)) return;
            if (!FastMayWrite("jackpot draw", true)) return;
            if (!TryWrite(cs + OffDrawWait, d, out var err)) { Stop("fast jackpot write failed: " + err, T("書き込みに失敗しました", "a memory write failed")); return; }
            _jpDraws++;
            _run.Draws++;
            _tot.Draws++;
            if (_jpDraws == 1) Write($"  FAST jackpot: wait to the next draw {w:0.000} -> {d:0.###} s (draws left {left}); the same for the rest of this jackpot");
        }

        // FastEvents: in state 4 after a round this plugin pressed, end the event the game waits for (phase 1)
        private void FastEvent(long cs)
        {
            var c = _config;
            if (!c.Enabled || !c.FastEvents || !_eventsOk || !_lastRoundOurs) return;
            int ev = BI32(OffEvent), phase = BI32(OffEventPhase);
            if (ev == 0 || phase != 1) return;
            if (ev == 1 || ev == 2 || ev == 5 || ev == 6)
            {
                // the game ends these when the hunter's action calls exe+0x668700, which only writes cs+0x78C = 1
                if (_blk[OffEventDone] == 1) return;
                if (!FastMayWrite("event", false)) return;
                if (!TryWrite(cs + OffEventDone, (byte)1, out var err)) { Stop("fast event write failed: " + err, T("書き込みに失敗しました", "a memory write failed")); return; }
                _run.Events++;
                _tot.Events++;
                Write($"  FAST event {ev}: wrote cs+0x78C = 1, as exe+0x{RvaEventDone:X} does when the hunter's action ends (the action itself goes on); queued {BitConverter.ToInt64(_blk, OffQueued)}");
            }
            else if (ev == 3 || ev == 4)
            {
                float t = BF32(OffEventTimer);
                if (!(t > 0f)) return;
                if (!(t <= 3f)) { FastNote("event:timer", $"  FAST event {ev} not ended: its timer cs+0x788 is {t} s, not 0 .. 3 s"); return; }
                if (!FastMayWrite("event", false)) return;
                if (!TryWrite(cs + OffEventTimer, 0f, out var err)) { Stop("fast event write failed: " + err, T("書き込みに失敗しました", "a memory write failed")); return; }
                _run.Events++;
                _tot.Events++;
                Write($"  FAST event {ev}: its timer cs+0x788 {t:0.000} -> 0 s; queued {BitConverter.ToInt64(_blk, OffQueued)}");
            }
            else FastNote($"event:{ev}", $"  FAST event {ev} not ended: only the events 1 to 6 are known");
        }

        // ---------- solo check (the same check as SlingerAutoLoad, with every read required) ----------
        private string SoloBlocker()
        {
            long pl;
            try { pl = Player.MainPlayer?.Instance ?? 0; } catch { pl = 0; }
            if (pl == 0) return "no main player";
            if (!TryRead(_exe + RvaPlayerMgr, out long sp) || !Plausible(sp)) return "sPlayer not readable";
            for (int i = 0; i < 24; i++)
            {
                if (!TryRead(sp + 0x58 + i * 0x740L, out long p)) return "the hunter slots are not readable";
                if (p == 0 || p == pl) continue;
                if (!Plausible(p) || !TryRead(p + 0xC, out byte f)) return $"hunter slot {i} is not readable";
                if ((f & 0xE) != 0) return "another hunter in the stage";
            }
            if (!TryRead(_exe + RvaNet, out long net)) return "the network object is not readable";
            if (net == 0) return null;
            if (!Plausible(net) || !TryRead(net + 0x258, out long s0)) return "the network session is not readable";
            if (s0 == 0) return null;
            if (!Plausible(s0) || !TryRead(s0 + 0x10, out long db0)) return "the quest session is not readable";
            if (db0 == 0) return null;
            if (!Plausible(db0) || !TryRead(db0 + 0xBFF0, out byte on)) return "the quest session flag is not readable";
            if ((on & 1) == 0) return null;
            var flags = new byte[16 * 0x130];
            if (!TryReadBytes(db0 + 0x66D0, flags, flags.Length)) return "the quest session members are not readable";
            int members = 0;
            for (int i = 0; i < 16; i++) if (flags[i * 0x130] != 0) members++;
            return members > 1 ? $"{members} members in the quest session" : null;
        }
    }
}
