# Bitwarden AutoType for Windows

> **Platform:** Windows 10 / Windows 11 Only

A powerful desktop application that brings KeePass-style auto-type functionality to Bitwarden on Windows. Automatically fill credentials into any application using customizable keyboard shortcuts and intelligent window detection.

![Auto-Type in Action](.github/images/autotype-demo.gif)

![Main Application Screenshot](.github/images/main-window.png)

## ✨ Features

- 🔐 **Auto-Type**: Automatically fill credentials using customizable keyboard sequences
- 🎯 **Smart Window Targeting**: Match by window title, process name, or class name with regex support
- 🔢 **TOTP Support**: Generate and auto-type time-based one-time passwords
- 🛡️ **Smart Elevation**: Runs without admin by default, auto-detects when elevation is needed (RDP, UAC)
- 💾 **Encrypted Backups**: Scheduled vault backups with AES-256-GCM encryption
- 🔄 **Updates**: Update from the tray menu with **Check for Updates...** (the app does not check by itself)
- 📌 **System Tray**: Runs in background with quick actions, live status, and a customizable hotkey trigger

---

## 📋 System Requirements

| Requirement | Details |
|------------|---------|
| **Operating System** | Windows 10 (1809+) or Windows 11 |
| **Runtime** | .NET 11.0 Runtime (included in installer) |
| **Bitwarden Account** | Cloud (bitwarden.com) or self-hosted instance |
| **Disk Space** | ~50 MB |
| **Permissions** | User-level (admin not required for most use cases) |

---

## 📥 Installation

### Step 1: Download the Installer

1. Go to the [Releases](https://github.com/modarken/Bitwarden-PowerTools/releases) page
2. Download the latest `Bitwarden.AutoType-win-Setup.exe`

### Step 2: Run the Installer

1. Double-click `Bitwarden.AutoType-win-Setup.exe`
2. Click **Yes** if Windows User Account Control prompts you
3. Follow the installation wizard

### Step 3: Launch the Application

The application will start automatically after installation and appear in your system tray.

---

## 🚀 Quick Start Guide

### First-Time Setup

#### 1. Open Settings

Right-click the system tray icon and select **Open Settings**.

The tray menu also gives you direct access to:

- **Enable Auto-Type** / **Disable Auto-Type**
- **Sync Now**
- **Backup** actions and backup status
- **Last sync**, **last backup**, and **last issue** status lines

![Settings Menu](.github/images/tray-menu.png)

#### 2. Configure Bitwarden Connection

In the Settings window:

1. **Server URL**: Enter your Bitwarden server URL
   - Cloud: `https://vault.bitwarden.com`
   - Self-hosted: Your server address (e.g., `https://bitwarden.mycompany.com`)

2. **Email**: Your Bitwarden account email

3. Click **Save Settings**

4. In **Authorization State**, choose one authorization path:
    - **Authorize With API Key**
       - Log in to your Bitwarden web vault
       - Go to **Settings** → **Security** → **Keys**
       - Copy **Client ID** and **Client Secret**
       - Enter them together with your **Master Password** in the app
    - **Authorize With Password**
       - Enter your **Master Password** directly
       - Enter **TOTP** only when your account requires it

5. Click **Confirm Authorization**

The app now separates:

- saved account settings
- stored authorization state
- one-time authorization input

A changed server address or email counts only after **Save Settings**, and then the app asks you to authorize again.

#### 3. Configure Hotkey (Optional)

1. In Settings, go to the **Hotkey** section
2. Set your preferred keyboard shortcut (default: `Ctrl+Shift+A`)
3. Click **Save**

---

## 📖 How to Use

### Basic Auto-Type

#### Step 1: Configure Auto-Type for a Bitwarden Entry

1. Open your Bitwarden web vault or desktop app
2. Select the entry you want to configure (e.g., "Gmail")
3. Scroll to **Custom Fields**
4. Click **+ New Custom Field**
5. Set:
   - **Name**: `AutoType:Custom`
   - **Type**: Text
   - **Value**: JSON configuration (see below)

![Custom Field in Bitwarden](.github/images/bitwarden-custom-field.png)

#### Step 2: Configure the Auto-Type Sequence

Paste this JSON into the **Value** field (customize as needed):

```json
{
   "Title": "^.*Gmail.*$",
   "Process": "^chrome$",
  "Sequence": "{USERNAME}{TAB}{PASSWORD}{ENTER}"
}
```

**Explanation:**
- **Title / Process / Class**: Optional regex matchers for the current window. If you provide more than one, they must all match.
- **ExcludeTitle / ExcludeProcess / ExcludeClass**: Optional regex filters that block a rule even when the include matchers pass.
- **Sequence**: What to type (see [Keyboard Sequences](#keyboard-sequences) below)

![Target Finder and Rule Composer](.github/images/target-finder-detected-window.png)

#### Step 3: Use Auto-Type

1. Open the target application (e.g., Gmail login page in browser)
2. Click on the username/password field
3. Press your configured hotkey (default: `Ctrl+Shift+A`)
4. Your credentials will be automatically typed!

---

## ⚙️ Configuration

### Keyboard Sequences

Build custom sequences using these placeholders:

| Placeholder | Description | Example |
|------------|-------------|---------|
| `{USERNAME}` | Bitwarden username/email | `user@example.com` |
| `{PASSWORD}` | Bitwarden password | `your-password` |
| `{TOTP}` | Time-based OTP (if configured) | `123456` |
| `{NAME}` | Entry name | `Gmail Account` |
| `{URL}` | Entry URL | `https://gmail.com` |
| `{NOTES}` | Entry notes | (your notes) |
| `{CUSTOM:FieldName}` | Custom field value | Value of custom field |
| `{TAB}` | Tab key | Moves to next field |
| `{ENTER}` | Enter key | Submits form |
| `{CONTROL:DOWN}a{CONTROL:UP}` | Keys held together, also with `SHIFT`, `ALT` and `LEFTWINDOWS` | Selects everything |
| `{DELAY=1000}` or `{1000}` | Wait 1000 milliseconds | Pauses typing |

Text arrives exactly as it is in Bitwarden, whatever your keyboard layout is. Characters that the layout of the window has are sent as ordinary keys, all others as Unicode characters, and so are letters while Caps Lock is on. A number in braces is a pause, but `{0}` to `{5}` type nothing and say what to write instead: older versions typed a value of the login for them. Write a pause that short as `{DELAY=5}`. A one-time code is calculated directly before it is typed. If a placeholder is not known, or the login has no such value, nothing is typed and a notification says what is missing. `{TOTP}` reads a secret or an `otpauth://totp/` address. Codes of Steam are not supported.

**Example Sequences:**

```json
// Simple login
{
   "Title": "^.*Login.*$",
  "Sequence": "{USERNAME}{TAB}{PASSWORD}{ENTER}"
}

// Login with TOTP
{
   "Title": "^.*Two-Factor Authentication.*$",
  "Sequence": "{TOTP}{ENTER}"
}

// Complex multi-step form
{
   "Title": "^.*Registration.*$",
  "Sequence": "{CUSTOM:FirstName}{TAB}{CUSTOM:LastName}{TAB}{USERNAME}{TAB}{PASSWORD}{TAB}{PASSWORD}{ENTER}"
}

// With delays for slow forms
{
   "Title": "^.*Slow Form.*$",
  "Sequence": "{USERNAME}{DELAY=500}{TAB}{DELAY=500}{PASSWORD}{DELAY=1000}{ENTER}"
}
```

### Window Targeting

You can target windows in two ways:

- Legacy mode: `Target` with `Type`
- Combined mode: any mix of `Title`, `Process`, `Class`, plus optional `ExcludeTitle`, `ExcludeProcess`, `ExcludeClass`

Combined mode is the most precise option and is the recommended format for new rules.

### System Tray Status

The tray icon is the app's control surface while it is running in the background.

- Left-click the tray icon to show or hide the main window.
- Right-click the tray icon to see the current Auto-Type status.
- Use **Sync Now** to refresh vault data without opening the main window.
- Use the tray status lines to check the last successful sync, last backup, and the last tray-reported issue.
- When the app cannot sign in or sync, **Last issue** and the **Authorization State** section in Settings give the reason in one sentence.

#### 1. Title (Recommended)

Matches the window title using regex:

```json
{
  "Target": "^.*Notepad.*$",
  "Type": "Title"
}
```

**Common Patterns:**
- `^.*Chrome.*$` - Any window with "Chrome" in the title
- `^Login - ` - Windows starting with "Login - "
- `Gmail.*Mozilla Firefox$` - Gmail tab in Firefox

#### 2. Process Name

Matches the executable name:

```json
{
  "Target": "chrome.exe",
  "Type": "Process"
}
```

#### 3. Window Class

Matches the window class (advanced):

```json
{
  "Target": "Chrome_WidgetWin_1",
  "Type": "Class"
}
```

#### 4. Combined Targeting

Match multiple window properties at once. Every include rule must match, and any exclude rule will block the match.

```json
{
   "Title": "^.*Gmail.*$",
   "Process": "^chrome$",
   "ExcludeTitle": ".*Incognito.*",
   "Sequence": "{USERNAME}{TAB}{PASSWORD}{ENTER}"
}
```

This is useful when a title match alone is too broad.

![Target Composer](.github/images/target-composer.png)

---

## 🛡️ Security Considerations

### Credential Storage

- ✅ API credentials are encrypted using **Windows DPAPI**
- ✅ Scheduled backup passwords are encrypted using **Windows DPAPI**
- ✅ Settings stored in `%LocalAppData%\Bitwarden-PowerTools`, each with a copy (`.bak`) of the same content. The newest version counts; while one of the two is in use by another program, it waits in `.next`. If a file cannot be read, the copy is used, and the unreadable file is kept as `.unreadable-` with the date. You can delete it; **Clear Stored Authorization** deletes the ones that can hold a sign-in.
- ✅ **Clear Stored Authorization** removes the vault key, the sign-in and the API key. The server address, the email, the hotkey, the password for scheduled backups and the backup files stay
- ✅ Master password is treated as one-time input and is not stored
- ✅ Sensitive stored values are protected per Windows user profile
- ✅ Protected by your Windows user account

### Self-Hosted Bitwarden Servers

The app checks the certificate of your server with Windows. If Windows trusts it, you are not asked anything.

If Windows does not trust it, for example because it is self-signed, the app sends nothing and asks in **Settings**. It shows who the certificate was issued to and by, its dates and its fingerprint. After a **Yes** it accepts exactly this certificate for exactly this server. Another certificate later brings the question back. If Windows trusted your server before, the app does not ask: it refuses another certificate and tries again. If you changed the certificate yourself, use **Clear Stored Authorization** and sign in again.

The app asks as well before it uses a server address with `http` for the first time, and when the server wants a weaker key setting (KDF iterations) than before. It never uses fewer than 5,000 PBKDF2 iterations, the limit of Bitwarden's own clients.

For more details, see [@docs/SSL-Certificate-Configuration.md](@docs/SSL-Certificate-Configuration.md).

### Elevation Detection

The application runs **without administrator privileges** by default. 

When it detects a protected window that requires elevation (e.g., RDP credential dialog, UAC prompt, Windows Security), it displays a warning banner:

Click **Restart as Administrator** to enable auto-type for these protected windows.

---

## 🔧 Advanced Features

### Scheduled Vault Backups

Configure automatic encrypted backups of your Bitwarden vault:

1. Open **Settings** → **Backup**
2. Enable **Scheduled Backups**
3. Set backup frequency and location
4. Choose a backup password
5. Backups are encrypted with AES-256-GCM

The scheduled backup password is stored locally using Windows DPAPI protection.

Backups can be verified or decrypted for manual recovery.
This app does not perform an in-place vault restore from backup files.
You can also export the current vault as plaintext JSON from the tray menu when you explicitly need a decrypted export.

### Multiple Auto-Type Configurations

You can add multiple `AutoType:Custom` fields to a single Bitwarden entry for different windows:

```json
// Custom Field 1: AutoType:Custom
{
   "Title": "^.*Login Page.*$",
  "Sequence": "{USERNAME}{TAB}{PASSWORD}{ENTER}"
}

// Custom Field 2: AutoType:Custom2
{
   "Title": "^.*Admin Panel.*$",
  "Sequence": "{CUSTOM:AdminUser}{TAB}{PASSWORD}{ENTER}"
}
```

---

---

## ❓ Troubleshooting

### Auto-Type Not Working

**Problem**: Nothing happens when I press the hotkey.

**Solutions:**
1. ✅ Check that auto-type is enabled:
   - Right-click tray icon → **Toggle Auto-Type** (should show checkmark)
2. ✅ Verify the hotkey isn't conflicting:
   - Try changing to a different hotkey in Settings
3. ✅ Check window targeting:
   - Right-click tray icon → **Current Window Info** to see window title
   - Verify your regex pattern matches
4. ✅ Test the regex pattern:
   - Use [regex101.com](https://regex101.com/) to test your pattern
   - Make sure to use `.NET (C#)` flavor

**Problem**: A rule is in Bitwarden, but the login is not in the list of the app.

- The line below the list says when entries could not be read or rules are not valid.
- Entries that belong to an organization cannot be read yet.
- Entries in the trash and in the archive are left out.

**Problem**: A message says that nothing, or only a part, was typed.

The app types into the window that was in front when you pressed the hotkey, and into no other. It stops for good when:
- another window comes to the front, also a dialog of the same program, or the window closes
- you press a key or a mouse button while it types
- the hotkey is still held down after two seconds
- the window title changes before the first key

Clear what was typed and press the hotkey again.

**Problem**: Auto-type works for most windows but not RDP/UAC prompts.

**Solution:**
- These are **protected windows** that require elevation
- Click **Restart as Administrator** when the yellow warning banner appears
- Or: Right-click the app in Start Menu → **Run as Administrator**

### Connection Issues

**Problem**: "Failed to connect to Bitwarden server"

**Solutions:**
1. ✅ Verify the server URL is correct:
   - Cloud: Must be `https://vault.bitwarden.com`
   - Self-hosted: Check with your administrator
2. ✅ Re-authorize from the **Authorization State** section:
   - Re-enter your master password
   - Re-copy Client ID and Client Secret from web vault if you use API key authorization
   - Make sure there are no extra spaces
3. ✅ Test network connectivity:
   - Open the Bitwarden web vault in a browser
   - Check firewall/antivirus isn't blocking the app
4. ✅ For self-hosted servers:
   - If the server certificate is not trusted by Windows, answer the question in **Settings**
   - Check that the server is reachable from your network
5. ✅ If the app reports re-authorization is required:
   - This happens after you change the server address or the email
   - Complete the authorization flow again before syncing

**Problem**: The app says "Sign-in stopped" or "Not connected, trying again"

- **Not connected, trying again**: the fault may pass, for example no network or a busy server. The app tries again by itself, with pauses that grow from 5 seconds to 15 minutes, or as long as the server asks for.
- **Sign-in stopped**: the app needs your answer in **Settings**, or the server refused the sign-in for a reason that does not go away by itself, such as a changed password or a withdrawn API key. The app stops asking until you choose **Sync Now**, save the settings, authorize the device again, or restart the app.

**Accounts that the app cannot read**

- Accounts with Bitwarden's newer "V2" encryption
- Accounts that use Argon2id instead of PBKDF2 as the key setting

The app tells the server its own version number, as current servers require (Vaultwarden 1.38.0 and later). The server uses it to refuse an account that the app could not decrypt.

### Update Errors

**Problem**: Updates fail or show errors

**Solutions:**
- ✅ The app does not check for updates by itself: right-click the tray icon and choose **Check for Updates...**
- ✅ Updates are delivered via GitHub Releases
- ✅ Ensure you have internet connectivity
- ✅ Run the app from the **installed location**, not the build folder
- ✅ Check that GitHub isn't blocked by your firewall

### Application Won't Start

**Problem**: Application crashes or doesn't appear in system tray

**Solutions:**
1. ✅ Check Windows Event Viewer for errors:
   - Open Event Viewer → **Windows Logs** → **Application**
   - Look for errors from "Bitwarden.AutoType"
2. ✅ Reinstall the application:
   - Uninstall via Windows Settings
   - Download latest installer
   - Install fresh
3. ✅ Check logs:
   - Open `%LocalAppData%\Bitwarden-PowerTools\logs`
   - Review log files for error messages

---

## 🏗️ Building from Source

Want to compile the application yourself? See our detailed guide:

```powershell
# Clone the repository
git clone https://github.com/modarken/Bitwarden-PowerTools.git
cd Bitwarden-PowerTools

# Restore dependencies
dotnet restore

# Build
dotnet build
```

For complete build instructions, including release packaging for maintainers, see [@docs/Building-and-Releasing.md](@docs/Building-and-Releasing.md).

---

## 🤝 Contributing

Contributions are welcome! Here's how you can help:

- 🐛 **Report Bugs**: Open an issue with detailed steps to reproduce
- 💡 **Request Features**: Share your ideas for improvements
- 📝 **Improve Documentation**: Fix typos, add examples, clarify instructions
- 💻 **Submit Code**: Fork, make changes, and open a pull request

Please ensure your contributions:
- Follow existing code style and patterns
- Include appropriate error handling
- Add comments for complex logic
- Don't introduce new dependencies without discussion

---

## 📄 License

This project is licensed under the **MIT License** - see the [LICENSE](LICENSE) file for details.

**TL;DR**: You can use, modify, and distribute this software freely, even for commercial purposes, as long as you include the original copyright notice.

---

## 🙏 Acknowledgments

This project builds on excellent work from:

- [**Bitwarden**](https://bitwarden.com/) - Open source password manager
- [**Velopack**](https://github.com/velopack/velopack) - Modern application installer and updater
- [**MahApps.Metro**](https://mahapps.com/) - Beautiful WPF UI framework
- [**CommunityToolkit.Mvvm**](https://github.com/CommunityToolkit/dotnet) - MVVM helpers

---

## ⚠️ Disclaimer

This is an **unofficial third-party tool** and is **not affiliated with or endorsed by Bitwarden, Inc.**

The developers of this tool:
- Have no access to your Bitwarden credentials
- Provide this software "as is" without warranty
- Are not responsible for any data loss or security issues
- Recommend backing up your vault regularly

**Use at your own risk.**

---

## 💰 Supporting This Project

This project is **free and open source**. If you find it useful, consider:

- ⭐ **Star this repository** - Helps others discover the project
- 🐛 **Report bugs** - Help improve quality for everyone
- 💬 **Share with friends** - Spread the word
- 📖 **Improve documentation** - Make it easier for newcomers
<!-- TODO: Add sponsor link when GitHub Sponsors is set up: - 💰 **[Sponsor development](https://github.com/sponsors/modarken)** - Support future features -->

### Planned Premium Features

Future development may include optional paid features:
- ☁️ Cloud sync for auto-type configurations across devices
- 👥 Team management with shared auto-type policies
- 🏢 Enterprise Active Directory integration
- 📊 Audit logging and compliance reporting
- 🎫 Priority support

The core auto-type functionality will **always remain free and open source** under the MIT license.

---

## 📞 Support & Community

Need help or want to discuss the project?

- 📖 **Documentation**: You're reading it! Check [@docs/README.md](@docs/README.md) for maintainer and technical docs
- 🐛 **Bug Reports**: [Open an issue](https://github.com/modarken/Bitwarden-PowerTools/issues)
- 💡 **Feature Requests**: [Start a discussion](https://github.com/modarken/Bitwarden-PowerTools/discussions)
- 💬 **Questions**: Check [existing discussions](https://github.com/modarken/Bitwarden-PowerTools/discussions)

---

**Made with ❤️ for the Bitwarden community**