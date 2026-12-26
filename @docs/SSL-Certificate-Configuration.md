# Which server the app talks to

The rules are in `Libraries/Bitwarden.Core/API/ServerConnection.cs`. Every request goes through `BitwardenApiFactory`, which applies them.

| Case | What happens |
|---|---|
| `https`, Windows trusts the certificate | Nobody is asked |
| `https`, Windows does not trust it and never did for this host and port | The handshake ends before a request is sent. The page Account shows the certificate and asks |
| `https`, Windows does not trust it but trusted this host and port before | The handshake ends, nobody is asked, and the app tries again later. After **Forget** beside the certificate, or after **Sign out**, the next sign-in asks |
| The certificate that the user accepted for this host and port | Used |
| Another certificate on that host and port that Windows does not trust | Asks again and says that it changed |
| `http` to `127.0.0.1`, `::1` or `localhost` | Used without a question |
| `http` to any other host and port | Nothing is sent until the user has agreed once |
| A redirect to another host or port, or from `http` to `https` | Not followed. Nothing more is sent |
| Anything else | Refused |

A question that is shown stays the same until it is answered or the account changes. The answer counts for the certificate that was shown.

## Settings

In `%LocalAppData%\Bitwarden-PowerTools\client.settings.json`:

| Name | Meaning |
|---|---|
| `trusted_certificate_server` | Host and port of the accepted certificate |
| `trusted_certificate_sha256` | Its SHA-256 fingerprint |
| `windows_trusted_server` | Host and port whose certificate Windows trusted |
| `asks_about_certificate_again` | The user chose **Forget** or signed out since then, so another certificate is asked about |
| `confirmed_http_server` | Host and port that may be used over `http` |
| `authorization_address` | The server address that the stored sign-in belongs to |

`AllowInvalidCertificates` from versions up to 1.4.1 disappears with the next save. `false` counts as "Windows trusted this server". `true` is ignored: it was the default, so it does not show that anybody chose it. A user whose server has a certificate that Windows does not trust gets the question once after the update. Until it is answered no logins are fetched, and auto-type has nothing to type.

## Key setting

- Below 5,000 PBKDF2 iterations nothing derived from the master password is sent (`KeyDerivationLimits`).
- If the number goes down for the same account, the app stops and asks. **Sign out** keeps the known number.
- No answer from a server removes the stored sign-in. **Sign out** and a sign-in with another account do, together with the API key.
