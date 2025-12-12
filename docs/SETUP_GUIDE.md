# AuthBridge Setup Guide

## Prerequisites

- Windows 10/11
- .NET 8 SDK
- A browser with active sessions to Claude/ChatGPT

## Installation

### Option 1: Build from Source

```powershell
# Clone or download the project
cd AuthBridge

# Restore dependencies
dotnet restore

# Build
dotnet build --configuration Release

# Run
dotnet run --project src\AuthBridge.UI.WinForms
```

### Option 2: MSI Installer (Coming Soon)

Download the latest release from the Releases page.

## First-Time Setup

### 1. Launch Application

After running, AuthBridge will appear as an icon in your system tray (bottom-right corner of Windows taskbar).

### 2. Add Your First Account

1. Right-click the tray icon
2. Click "Accounts..."
3. Select your provider (Claude or ChatGPT)
4. Click "Add Account"
5. Enter a display name (e.g., "My Claude Pro")

### 3. Connect Your Account

#### For Claude:

1. Log into [claude.ai](https://claude.ai) in your browser
2. Press F12 to open DevTools
3. Go to **Application** tab → **Cookies** → `https://claude.ai`
4. Find the cookie named `sessionKey`
5. Copy its **Value** (long string starting with `sk-ant-`)
6. In AuthBridge, select your Claude account and click "Connect"
7. Paste the sessionKey value
8. Click "Connect"

#### For ChatGPT:

1. Log into [chat.openai.com](https://chat.openai.com) in your browser
2. Press F12 to open DevTools
3. Go to **Network** tab
4. Make any chat request
5. Click on any `backend-api` request
6. Find the `Authorization` header
7. Copy the token after `Bearer ` (starts with `eyJ...`)
8. In AuthBridge, select your ChatGPT account and click "Connect"
9. Paste the access token
10. Click "Connect"

### 4. Start the Proxy Server

1. Right-click the tray icon
2. Click "Start Server"
3. You'll see a notification: "Server started on port 8000"

### 5. Configure Your AI Client

Point your client to use AuthBridge:

```
Base URL: http://localhost:8000/v1
API Key: any-value (not checked)
```

#### Example: Using with OpenAI Python SDK

```python
from openai import OpenAI

client = OpenAI(
    base_url="http://localhost:8000/v1",
    api_key="not-needed"
)

response = client.chat.completions.create(
    model="claude-3-5-sonnet-20241022",  # Or use gpt-4 to auto-map
    messages=[
        {"role": "user", "content": "Hello!"}
    ]
)

print(response.choices[0].message.content)
```

#### Example: Using with curl

```bash
curl http://localhost:8000/v1/chat/completions \
  -H "Content-Type: application/json" \
  -d '{
    "model": "claude-3-5-sonnet-20241022",
    "messages": [{"role": "user", "content": "Hello!"}]
  }'
```

## Multi-Turn Conversations

For multi-turn conversations with context retention, include a session ID header:

```bash
curl http://localhost:8000/v1/chat/completions \
  -H "Content-Type: application/json" \
  -H "X-Client-Session-ID: my-conversation-123" \
  -d '{
    "model": "claude-3-5-sonnet-20241022",
    "messages": [{"role": "user", "content": "Remember my name is Alice."}]
  }'

# Follow-up request with same session ID
curl http://localhost:8000/v1/chat/completions \
  -H "Content-Type: application/json" \
  -H "X-Client-Session-ID: my-conversation-123" \
  -d '{
    "model": "claude-3-5-sonnet-20241022",
    "messages": [{"role": "user", "content": "What is my name?"}]
  }'
```

**Note**: Session ID is optional but recommended for multi-turn conversations. If omitted, a default session is used.

## Configuration

### Changing Proxy Port

1. Right-click tray icon → "Settings..."
2. Change "Proxy Port" to your desired port
3. Click "Save"
4. Restart the server

### Start with Windows

1. Right-click tray icon → "Settings..."
2. Check "Start with Windows"
3. Click "Save"

AuthBridge will automatically launch when you log in.

### Auto-Start Server

1. Right-click tray icon → "Settings..."
2. Check "Auto-start server on launch"
3. Click "Save"

### Load Balancing

If you have multiple accounts for the same provider:

1. Right-click tray icon → "Settings..."
2. Choose a strategy:
   - **RoundRobin**: Rotate between accounts
   - **LeastUsed**: Prefer accounts with fewer requests
   - **Priority**: Use highest-priority account first
   - **Random**: Random selection

## Troubleshooting

### If tools stop responding, check the tray icon status and reconnect expired accounts

1. Look at the tray icon color:
   - **Green**: Server running, accounts healthy
   - **Gray**: Server stopped
2. Open Accounts window to check account status:
   - **Green**: Connected and healthy
   - **Yellow**: Rate limited (temporary)
   - **Salmon**: Session expired - needs reconnection
   - **Red**: Error state

### "Account not authenticated" Error

Your session token has expired. Re-connect the account:
1. Open Accounts window
2. Select the account
3. Click "Connect"
4. Enter fresh credentials from your browser

### "No available accounts" Error

- Ensure at least one account is connected (green status)
- Check that the account supports the requested model

### "All accounts are rate-limited" Error

All your accounts have been rate-limited. Wait 15 minutes or add more accounts.

### Server Won't Start

- Check if port 8000 is already in use
- Try changing to a different port in Settings
- Run as Administrator if needed for port binding

### Viewing Logs

**In Application:**
1. Right-click tray icon → "Logs..."
2. Monitor real-time request logs
3. Click "Copy All" to export for debugging

**On Disk:**
Logs are saved to: `%LOCALAPPDATA%\AuthBridge\logs\authbridge_YYYYMMDD.log`

## Security Best Practices

1. **Don't share your session tokens** - They provide full access to your account
2. **Keep AuthBridge updated** - Security fixes are released regularly
3. **Lock your computer** - Tokens are encrypted but accessible when logged in
4. **Use strong Windows password** - DPAPI encryption is tied to your login

## FAQ

**Q: Will this get my account banned?**
A: AuthBridge mimics browser requests, but excessive automation may violate terms of service. Use responsibly.

**Q: How often do I need to re-authenticate?**
A: Sessions typically last 1-2 weeks. AuthBridge will show a balloon notification when sessions expire.

**Q: Can I use this over a network?**
A: By default, no. The proxy only binds to localhost for security.

**Q: Does this work with streaming?**
A: Yes, streaming responses are supported.

**Q: What happens when an account is rate-limited?**
A: AuthBridge automatically switches to the next available account and marks the rate-limited one for a 15-minute cooldown.