# Programs with administrator rights

Windows lets no program send keys to one with a higher integrity level. VaultHand runs without administrator rights, so it cannot type into a program that has them.

## Before each press

`ElevationHelper.CheckProcess` compares the integrity level of the target with its own. Windows refuses the look at some processes; that counts as "needs administrator rights" when the reason is a missing right, and as "unknown" otherwise. In both cases nothing is typed and a note appears over the window (`HotkeyNotes`). It stays until it is answered, and it comes with every press.

If the note could not be placed on top, a message of Windows says the same.

## The restart

"Restart as administrator" starts the program once more with the verb `runas` and `--after-admin-restart` (`AdminRestart`). Windows shows its question.

- **Yes:** the new VaultHand waits until the old one has ended, gets the logins from the server and then says that the hotkey can be pressed again. It types nothing by itself, and it is told nothing about the window or the login.
- **No:** VaultHand goes on as before, and the note says so.
- With the password of another Windows user the new VaultHand has the settings of that user, so usually no logins. A note says it.

The rights stay until VaultHand ends. The next normal start is without them.

The question of Windows itself runs on a desktop of its own that no program can type into.
