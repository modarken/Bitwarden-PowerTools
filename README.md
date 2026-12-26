# VaultHand

VaultHand types the logins of your Bitwarden vault into other Windows programs. Click into the user name field, press a hotkey, pick the login. The next time VaultHand knows it.

![VaultHand types a login into a program](.github/images/autotype-demo.gif)

VaultHand works with Bitwarden and Vaultwarden, but it is not made or supported by Bitwarden, Inc. Up to version 1.4.1 its name was Bitwarden AutoType.

## What it does

- **No setup for each login.** Pick a login once in a program, and VaultHand remembers it for that program.
- **All logins are one search away.** The list after the hotkey searches your whole vault.
- **Pieces.** Type only the user name, the password, the one-time code or another field, for sign-ins on several pages.
- **Rules** for special cases: another order of keys, a certain window, or the same on all your PCs.
- **Works with Bitwarden and Vaultwarden**, in the cloud or on your own server.
- **Says what is wrong.** The page Home and the icon at the clock show whether the sign-in, the logins and the hotkey work.

## What you need

- Windows 10 (version 1809 or later) or Windows 11
- An account at bitwarden.com or on your own server

VaultHand cannot read accounts with Bitwarden's newer "V2" encryption, accounts that use Argon2id as the key setting, and logins of an organization.

## Install

1. Download `VaultHand-Setup.exe` from the [releases](https://github.com/modarken/Bitwarden-PowerTools/releases).
2. Run it. It installs for your Windows user only and needs no administrator rights.

**You have version 1.4.1 or older? Do not run the installer over it.** Right-click the icon at the clock and choose **Check for Updates**. An installer deletes the old program folder, where your backups may be. If you have to use it, first copy the folder `%LOCALAPPDATA%\Bitwarden.AutoType\Backups` to another place.

VaultHand starts with Windows and stays at the clock. A click on its icon opens the window, and so does a start from the start menu.

![The page Home](.github/images/main-window.png)

## Sign in

Open the page **Account**.

1. Enter the address of your server, for example `https://vault.bitwarden.com`, and your email.
2. Choose how to sign in:
   - **Personal API key** (you find it in your web vault under Settings, Security, Keys), together with your master password. This also works with every kind of two-step login.
   - **Master password**, with the code from your authenticator app if your account asks for one.
3. Choose **Sign in**.

The master password is used once and is not saved.

## Type a login

1. Click into the user name field of a program.
2. Press **Ctrl + Alt + A**. You can choose another hotkey on the page **Hotkey**.
3. Pick a login from the list, with its number or the arrow keys and Enter. Type a few letters to search.

The first time in a program, VaultHand does not press Enter at the end, so that you can look at the fields first. After that the same window gets the login at once, with Enter. You can change both for each program on the page **Logins**, and forget a program there. If you wrote a sequence of your own with an Enter in the middle, that one is pressed the first time too, because the rest belongs to the next page.

The list always comes in browsers, terminals, remote desktops and the box "Windows Security", because there the title of a window proves nothing. Only a rule types at once there. VaultHand knows the common programs of these kinds by their name. If yours types at once, turn off **Type at once in this window** for it on the page **Logins**.

![The page Logins](.github/images/logins.png)

### Only a piece

These keys work in the list, for the login that is marked:

| Key | Types |
|---|---|
| Enter | What VaultHand proposes for this login |
| Ctrl + Enter | All: user name, Tab, password |
| Ctrl + U | The user name |
| Ctrl + P | The password |
| Ctrl + T | The one-time code |

**More** has the other fields of the login, and the previous password if there is one. When you typed the user name, the next press within two minutes proposes the password, and then the code. This also holds when a rule typed the first page and does not fit the second. Only a rule for the second page types at once there.

### While it types

VaultHand types into the window that was in front when you pressed the hotkey, and into no other. It stops when another window comes to the front, when you press a key or a mouse button, or when the title of the window changes before the first key.

### Programs that run as administrator

Windows lets no program type into one that has more rights. VaultHand then shows a note with **Restart as administrator**. Windows asks you, and after the restart you press the hotkey again. VaultHand keeps these rights until it ends. It cannot type into the question of Windows for administrator rights itself.

![The note over a window with administrator rights](.github/images/admin-window.png)

## The two questions

- **A login that is new in a program:** Windows asks for your PIN or fingerprint before the login is typed there for the first time. Without Windows Hello, VaultHand asks for the master password. A login with a rule for this window does not ask, and neither does one that names the path of the program (see below).
- **A login with "Master password re-prompt" in Bitwarden:** VaultHand asks for the master password, also when a rule names the login. For two minutes after your answer, more presses for the same login in the same program do not ask again, unless you type another login there in between.

They stop somebody who sits at your unlocked PC. They do not stop malicious software that already runs under your Windows account.

## Programs from Bitwarden's own app

Bitwarden's desktop app can write a program into the address list of a login. VaultHand reads these marks:

| Address | Fits |
|---|---|
| `desktopapp://…` | The program at that path |
| `apptitle://Ledger` | A window with "Ledger" in its title. The list comes until you have picked the login there once |

## Rules

You do not need a rule to type a login. Make one for another order of keys, for a certain window of a program, or to have the same on all your PCs.

1. Open the page **Rules** and choose **Make a rule**.
2. Drag the target onto the sign-in window.
3. Choose what to type.
4. Copy the name and the value, and add them to the login in your vault as a text field.

![The rule maker](.github/images/target-finder-detected-window.png)

The field has the name `AutoType:Custom`. A login can have several fields with this name, one for each window.

![The field in the vault](.github/images/bitwarden-custom-field.png)

```json
{
  "Title": "^Ledger\\ Desk\\ 8\\ -\\ Sign\\ in$",
  "Process": "^ledgerdesk$",
  "ExcludeTitle": "Report",
  "Sequence": "{USERNAME}{TAB}{PASSWORD}{TAB}{TOTP}{ENTER}"
}
```

![The same rule in the rule maker](.github/images/target-composer.png)

- `Title`, `Process` and `Class` are patterns (.NET regular expressions). All that are there have to fit. `Process` is the name of the program without `.exe`.
- `ExcludeTitle`, `ExcludeProcess` and `ExcludeClass` block the rule when one of them fits.
- **Name the program in every rule.** Any web page can choose its title. A rule with only a title gives the login to every page that calls itself like that.
- Older rules with `Target` and `Type` still work.
- A field with the name `AutoType` that holds only a sequence sets what is typed for this login where it has no rule.

### Words and keys

| In the sequence | Types |
|---|---|
| `{USERNAME}` `{PASSWORD}` `{TOTP}` | User name, password, one-time code |
| `{NAME}` `{URL}` `{NOTES}` | Name, address and notes of the login |
| `{FIELD:pin}` or `{CUSTOM:pin}` | The field "pin" of the login |
| `{CLEARFIELD}` | Empties the field first |
| `{NEXT}` | Nothing. The rest follows at the next press of the hotkey within two minutes. Without a rule, this needs the same window title; otherwise the list comes and proposes the next part |
| `{DELAY=1000}` or `{1000}` | A pause of 1000 milliseconds. From 0 to 5 only as `{DELAY=5}` |
| `{TAB}` `{ENTER}` `{SPACE}` `{BACK}` `{DELETE}` `{INSERT}` `{ESCAPE}` | These keys |
| `{UP}` `{DOWN}` `{LEFT}` `{RIGHT}` `{HOME}` `{END}` `{PGUP}` `{PGDOWN}` | These keys |
| `{F1}` to `{F12}` `{CAPSLOCK}` `{NUMLOCK}` `{SCROLLLOCK}` `{PRINTSCREEN}` | These keys |
| `{SHIFT}` `{CONTROL}` `{ALT}` `{LEFTWINDOWS}` `{RIGHTWINDOWS}` | These keys. `LEFT` and `RIGHT` can stand before `SHIFT`, `CONTROL` and `ALT` |
| `{CONTROL:DOWN}a{CONTROL:UP}` | Keys held together |
| `{ENTER:100}` | A key that is held for 100 milliseconds |
| `{VK54}` | A key by its [number in Windows](https://learn.microsoft.com/windows/win32/inputdev/virtual-key-codes) |
| `{LEFTCURLYBRACE}` `{RIGHTCURLYBRACE}` | `{` and `}` |

Everything else is typed as it is. If a word is unknown, or the login has no such value, nothing is typed and a note says what is missing.

`{TOTP}` reads a secret or an `otpauth://totp/` address. The code is calculated directly before it is typed, and when only a few seconds are left, VaultHand waits for the next one. Codes of Steam are not supported.

## At the clock

A click on the icon opens and closes the window. A right click opens the menu.

![The menu at the clock](.github/images/tray-menu.png)

The icon has a mark when something needs your attention. A message of Windows says it too: once for a fault that may pass, and once a day for one that stays.

## Updates

VaultHand looks for a new version once a day and says so. It loads and installs nothing before you click. You can turn the look off on the page **About and updates**.

## Backups

Up to version 1.4.1 VaultHand could back up the vault. This has been taken out. Bitwarden can do it itself: open your web vault, **Tools**, **Export vault**, and choose the encrypted format with a password of its own.

VaultHand itself deletes none of your backup files. But version 1.4.1 usually kept them in its own program folder, `%LOCALAPPDATA%\Bitwarden.AutoType\Backups`. An installer deletes this folder, and so does removing the program. So VaultHand copies the files to a safe place and tells you where they are. The originals stay.

- **Encrypted files** (`.bwbackup`) go to the folder `VaultHand old backups` in your documents.
- **Files without encryption** go to `%LOCALAPPDATA%\VaultHand old backups`, because your documents may be in a cloud. Anybody who gets at your Windows account can read them. Move them to a safe place, or delete them.

If a copy does not work, VaultHand says so at each start until it does. If you run an installer over version 1.4.1, it deletes the old folder shortly after, also when a file in it could not be copied. VaultHand then tells you the names of the files that are gone, but it cannot bring them back.

**Before you remove the program or run an installer again, look whether your old backups are in a folder outside the program folder.**

Version [1.4.1](https://github.com/modarken/Bitwarden-PowerTools/releases/tag/v1.4.1) is the last one that can open the files. Do not install it beside or over VaultHand, and do not start its portable version there either: both use the same settings and the same hotkey. Use another PC or another Windows account:

1. Copy the backup file there.
2. Install version 1.4.1 there.
3. Right-click its icon at the clock, choose **Backup**, then **Decrypt Backup to JSON**, and type the password of the backup.
4. The new file holds all your logins in plain text. Delete it as soon as you have what you need.

## What is saved, and how

In `%LocalAppData%\Bitwarden-PowerTools`, for your Windows user only:

- The vault key and the sign-in, protected by Windows (DPAPI) for your Windows account. Any program that runs under your account can ask Windows for them.
- Which login belongs to which program, protected in the same way, without names, user names or passwords.
- The hotkey and other settings, without protection. They have no secrets.
- The logins themselves are only in memory. After a restart VaultHand gets them from the server again.

The files with the sign-in and the settings have a copy (`.bak`). One that cannot be read is kept with `.unreadable-` and the date in its name. If you put back an older settings file by hand, delete its `.bak` and `.next` beside it, because the newest one counts. **Sign out** on the page Account removes the vault key, the sign-in, the API key and such unreadable files. The server address, the email, the hotkey and the remembered programs stay.

## Your own server

VaultHand checks the certificate of your server with Windows. If Windows does not trust it, for example because you made it yourself, VaultHand sends nothing and asks on the page **Account**. After a Yes it accepts exactly this certificate for exactly this server.

If Windows trusted your server before, VaultHand refuses another certificate and tries again. If you changed it yourself, choose **Forget** beside the certificate and sign in again.

VaultHand also asks before it uses an address with `http`, and when the server wants a weaker protection of your master password than before. More in [@docs/SSL-Certificate-Configuration.md](@docs/SSL-Certificate-Configuration.md).

## When something does not work

| What you see | What to do |
|---|---|
| Nothing happens after the hotkey | Open the window. Home says whether the hotkey is on and whether another program uses it |
| A character like ą appears | On some keyboards Ctrl + Alt + A types one. Choose another hotkey |
| "The server refuses the sign-in" | Choose **Sign in again**. Copy the API key again from the web vault |
| "The server cannot be reached" | Nothing. The logins still work, and VaultHand tries again by itself |
| A login is not in the list | It belongs to an organization, is in the trash or the archive, or was added a moment ago: choose **Get logins now** |
| Only a part was typed | A key was pressed or another window came to the front. Empty the fields and press the hotkey again |
| A rule is not used | The page **Rules** shows the ones that cannot be read, and why |

Something else? [Open an issue](https://github.com/modarken/Bitwarden-PowerTools/issues). Please never put passwords, your server address or the contents of your settings into it.

## Build it yourself

You need the .NET 11 SDK on Windows.

```powershell
git clone https://github.com/modarken/Bitwarden-PowerTools.git
cd Bitwarden-PowerTools
dotnet build
dotnet test
```

Releases are described in [@docs/Building-and-Releasing.md](@docs/Building-and-Releasing.md), and how to help in [CONTRIBUTING.md](CONTRIBUTING.md).

## License

[MIT](LICENSE). The software comes without any warranty.

Thanks to [Bitwarden](https://bitwarden.com/), [Vaultwarden](https://github.com/dani-garcia/vaultwarden), [Velopack](https://github.com/velopack/velopack) and the [.NET Community Toolkit](https://github.com/CommunityToolkit/dotnet).
