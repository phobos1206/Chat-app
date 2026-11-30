# SimpleChat (TCP/TLS + UDP + multicast + HTTP API + async/await + SQLite) - team of 2

Based on the "SimpleChat" UI description. Network Programming course topics:
TCP client/server, NetworkStream, UDP, broadcast, multicast, async/await, multi-client server,
UI-safe updates, HTTP/REST + JSON, SMTP email, TLS.

## Run
Needs the .NET 8 SDK (client needs Windows). First build needs internet (NuGet: Microsoft.Data.Sqlite).

    dotnet run --project SimpleChatServer -- 5000      # terminal 1
    dotnet run --project SimpleChatClient              # terminal 2, 3 ...

Or double-click `build-exe.bat` to get single-file .exe programs in `publish\`.
The database file `simplechat.db` is created next to the server program.

## Screens (from the description)
1. Login  2. Register (checks: unique username, email format, password rule, confirm)
3. Main Chat: Header (logo, search, profile, logout) + Sidebar + Chat Window
4. User Search popup (header search or "New Chat" -> pick a user -> Start Chat)

## Features
Core: Register, Login/Logout, Search users, Create/Open conversation, Send message,
View history, Delete own message (right-click your bubble).
Optional done: online/offline status, unread counter, real-time messaging (TCP sockets).
Not done: edit profile / avatar upload (avatar = colored initial).

## Database (SQLite)
Users(user_id, username, email, password_hash, password_salt, avatar, status, created_at)
Conversations(conversation_id, created_at)
Conversation_Members(conversation_id, user_id)     -- the two people of each 1-1 chat
Messages(message_id, conversation_id, sender_id, content, sent_at, is_read)
Passwords are stored as salted PBKDF2-SHA256 hashes, never as plain text.

## Protocol (UTF-8, one line per message, '|' separates fields)
Client -> server: REGISTER|user|email|pass, LOGIN|user|pass, LOGOUT, CONVS, SEARCH|text,
OPEN|user, HISTORY|convId, SEND|convId|text, READ|convId, DELETE|msgId
Server -> client: OK|LOGIN|id|user|email, OK|REGISTER, ERR|kind|msg, CONV|id|user|online|unread|time|last,
RESULTS|a:1,b:0, OPENED|convId|user, CLEAR|convId, HMSG|..., MSG|convId|msgId|sender|time|text,
DELETED|convId|msgId, STATUS|user|0/1

## Work split
| Person | Project | Main files |
|---|---|---|
| A - Server + DB | SimpleChatServer | ChatHub.cs, Database.cs, ClientSession.cs |
| B - Client + UI | SimpleChatClient | AuthForm, MainForm, UserSearchForm, MessageView, ChatService |

## Quick test
1. Start the server. Start two clients. Register `an` and `binh` (password e.g. `abc123`).
2. Login `an` in client 1, `binh` in client 2. The server console shows the logins.
3. In `an`: New Chat -> search `binh` -> Start Chat -> send a message.
4. In `binh`: the conversation appears with an unread badge; open it -> the badge disappears.
5. Right-click your own bubble -> Delete message (disappears on both sides).
6. Close `binh` -> `an` sees the status go offline. Log in again -> history is still there.

## Network features by course chapter (ports = N, N+1, N+2, N+3; default N = 5000)
| Port | Protocol | What it does | Chapter |
|---|---|---|---|
| 5000 | TCP + TLS (SslStream) | the chat itself, one Task per client | 2, 4, 5, 6 |
| 5001 | UDP | `PING\|token` -> `PONG\|token` (button **Ping**: timeout + 3 retries); `DISCOVER` -> `SERVER\|port` (button **Find** on the login screen = UDP broadcast) | 3, 5 |
| 5002 | UDP multicast 239.255.42.99 | type `/announce text` in the server console -> every client shows a yellow banner | 5 |
| 5003 | HTTP (HttpListener) | `GET /api/stats`, `GET /api/online`, header `X-Api-Key`; client button **Server info** uses HttpClient + JSON | 6 |
| SMTP | SmtpClient + STARTTLS | welcome email after Register (off unless SIMPLECHAT_SMTP_HOST / _USER / _PASS are set) | 6 |

Notes
- Windows Firewall must allow the server for TCP 5000, UDP 5001-5002 and TCP 5003.
- The HTTP API listens on all interfaces only when the server runs as administrator; otherwise on localhost only.
- API key: environment variable SIMPLECHAT_API_KEY (default `simplechat-demo`).
- Example to test: `curl -H "X-Api-Key: simplechat-demo" http://localhost:5003/api/stats`

## Security note
The TCP stream is now encrypted with TLS (TLS 1.2/1.3). The server creates a self-signed certificate `server.pfx`
next to the program. The client remembers the certificate fingerprint of each server in
`%AppData%\SimpleChat\known_servers.txt` (like SSH). If you delete `server.pfx` the server gets a new certificate and
clients will refuse it: delete that line in `known_servers.txt`. The HTTP API is plain HTTP with an API key (demo only).
