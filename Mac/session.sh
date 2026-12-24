#!/bin/bash
set -euo pipefail
here="$(cd "$(dirname "$0")/.." && pwd)"
export AGENTPULSE_PROFILE="${AGENTPULSE_PROFILE:-0}"
[[ "$AGENTPULSE_PROFILE" =~ ^(0|[1-9][0-9]?)$ ]] || exit 2
root="$HOME/Library/Application Support/AgentPulse/$AGENTPULSE_PROFILE"
umask 077
mkdir -p "$root"
if [[ "$AGENTPULSE_PROFILE" != 0 ]]; then
  export CODEX_HOME="$root/codex" CLAUDE_CONFIG_DIR="$root/claude"
  mkdir -p "$CODEX_HOME" "$CLAUDE_CONFIG_DIR"
fi
unset OPENAI_API_KEY CODEX_API_KEY ANTHROPIC_API_KEY ANTHROPIC_AUTH_TOKEN CLAUDE_CODE_OAUTH_TOKEN
export AGENTPULSE_BIN="$here/out/AgentPulse.app/Contents/MacOS/AgentPulse"
case "${1:-run}" in
  login-codex) exec codex login ;;
  login-claude) exec claude auth login --claudeai ;;
  run) exec "$AGENTPULSE_BIN" ;;
  claude) exec claude --settings '{"statusLine":{"type":"command","command":"\"$AGENTPULSE_BIN\" --capture"}}' ;;
  *) exit 2 ;;
esac
