"""A stand-in for Claude Code in stream-json mode, for Dilo's tests and CI checks.

It answers each user message with the dictation between the markers, with "no terra" fixed to "Noctera".
A dictation holding "slow please" is answered after 5 seconds; one holding "rewrite please" gets a whole
new text back. `auth status --json` reports a sign-in.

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
for line in sys.stdin:
    line = line.strip()
    if not line:
        continue
    msg = json.loads(line)
    content = msg["message"]["content"]
    if log:
        with open(log, "a", encoding="utf-8") as f:
            f.write(content + "\n----\n")
    text = content.split("<<<", 1)[1].rsplit(">>>", 1)[0].strip()
    if "slow please" in text:
        time.sleep(5)
    if "Instruction:" in content:
        answer = "Formally: " + text
    elif "rewrite please" in text:
        answer = "Sure! Here is a completely different message that says something else entirely."
    else:
        answer = text.replace("no terra", "Noctera").replace("No terra", "Noctera")
        if "=>" in swap:
            old, new = swap.split("=>", 1)
            answer = re.sub(re.escape(old), new, answer, flags=re.IGNORECASE)
    print(json.dumps({"type": "assistant", "message": {"content": [{"type": "text", "text": answer}]}}), flush=True)
    print(json.dumps({"type": "result", "subtype": "success", "is_error": False, "result": answer}), flush=True)
