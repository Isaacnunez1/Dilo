"""A stand-in for Claude Code in stream-json mode, for Dilo's tests and CI checks.

It answers each user message with the dictation between the markers, with "no terra" fixed to "Noctera".
A dictation holding "slow please" is answered after 5 seconds; one holding "rewrite please" gets a whole
new text back; one asking "could you make that shorter" is judged a command ("COMMAND: make it shorter").
Each answer reports token usage like Claude Code does, and a get_usage control request gets plan limits back.
`auth status --json` reports a sign-in. A request to the command step ("What they said…") is answered with
FAKE_CLAUDE_COMMANDS (lines separated by |), or the text of the file FAKE_CLAUDE_COMMANDS_FILE names, or WORDS.

For Dilo's own checks: FAKE_CLAUDE_SWAP="word=>other" also swaps a word, and FAKE_CLAUDE_LOG names a file
that gets each message Dilo sent.
"""
import json
import os
import re
import sys
import time

swap = os.environ.get("FAKE_CLAUDE_SWAP", "")
log = os.environ.get("FAKE_CLAUDE_LOG")

args = sys.argv[1:]
if args[:2] == ["auth", "status"]:
    print(json.dumps({"loggedIn": True, "authMethod": "claude.ai"}))
    sys.exit(0)

print(json.dumps({"type": "system", "subtype": "init", "args": args}), flush=True)
cost = 0.0
for line in sys.stdin:
    line = line.strip()
    if not line:
        continue
    msg = json.loads(line)
    if msg.get("type") == "control_request":
        limits = {"five_hour": {"utilization": 12, "resets_at": "2030-01-01T17:30:00Z"},
                  "seven_day": {"utilization": 41.5, "resets_at": "2030-01-05T09:00:00Z"}}
        print(json.dumps({"type": "control_response", "response": {"subtype": "success", "request_id": msg.get("request_id"),
              "response": {"subscription_type": "max", "rate_limits": limits}}}), flush=True)
        continue
    content = msg["message"]["content"]
    if log:
        with open(log, "a", encoding="utf-8") as f:
            f.write(content + "\n----\n")
    text = content.split("<<<", 1)[1].rsplit(">>>", 1)[0].strip()
    if "slow please" in text:
        time.sleep(5)
    if "What they said, between the markers:" in content:
        answer = os.environ.get("FAKE_CLAUDE_COMMANDS", "WORDS").replace("|", "\n")
        if os.environ.get("FAKE_CLAUDE_COMMANDS_FILE") and os.path.exists(os.environ["FAKE_CLAUDE_COMMANDS_FILE"]):
            with open(os.environ["FAKE_CLAUDE_COMMANDS_FILE"], encoding="utf-8") as f:
                answer = f.read().strip()
    elif "could you make that shorter" in text.lower():
        answer = "COMMAND: make it shorter"
    elif "Instruction:" in content:
        answer = "Formally: " + text
    elif "rewrite please" in text:
        answer = "Sure! Here is a completely different message that says something else entirely."
    else:
        answer = text.replace("no terra", "Noctera").replace("No terra", "Noctera")
        if "=>" in swap:
            old, new = swap.split("=>", 1)
            answer = re.sub(re.escape(old), new, answer, flags=re.IGNORECASE)
    print(json.dumps({"type": "assistant", "message": {"content": [{"type": "text", "text": answer}]}}), flush=True)
    cost += 0.0005
    usage = {"input_tokens": 3, "cache_creation_input_tokens": 40, "cache_read_input_tokens": 3400, "output_tokens": len(answer.split()) * 2}
    print(json.dumps({"type": "result", "subtype": "success", "is_error": False, "result": answer,
                      "usage": usage, "total_cost_usd": cost,
                      "modelUsage": {"claude-" + args[args.index("--model") + 1] + "-1-2": {}}}), flush=True)
