# Which server the app talks to

The rules are in `Libraries/Bitwarden.Core/API/ServerConnection.cs`. Every request goes through `BitwardenApiFactory`, which applies them.

| Case | What happens |
|---|---|
| `https`, Windows trusts the certificate | Nobody is asked |
| `https`, Windows does not trust it | The handshake ends before a request is sent. Settings show the certificate and ask |
| The certificate that the user accepted for this host and port | Used |
| Another certificate on that host and port that Windows does not trust | Asks again and says that it changed |
| `http` to `127.0.0.1`, `::1` or `localhost` | Used without a question |
| `http` to any other host and port | Nothing is sent until the user has agreed once |
| Anything else | Refused |

## Settings

In `%LocalAppData%\Bitwarden-PowerTools\client.settings.json`:

| Name | Meaning |
|---|---|
| `trusted_certificate_server` | Host and port of the accepted certificate |
| `trusted_certificate_sha256` | Its SHA-256 fingerprint |
| `confirmed_http_server` | Host and port that may be used over `http` |
| `authorization_address` | The server address that the stored sign-in belongs to |

`AllowInvalidCertificates` from versions up to 1.4.1 is ignored and disappears with the next save. It was on by default, so it does not show that anybody chose it. A user whose server has a certificate that Windows does not trust gets the question once after the update. Until it is answered no logins are fetched, and auto-type has nothing to type.

## Key setting

- Below 5,000 PBKDF2 iterations nothing derived from the master password is sent (`KeyDerivationLimits`).
- If the number goes down for the same account, the app stops and asks.
- No answer from a server removes the stored sign-in. A change of the account settings or **Clear Stored Authorization** does.
