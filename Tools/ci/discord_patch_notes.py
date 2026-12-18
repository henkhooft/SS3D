#!/usr/bin/env python3
"""Post a short, silent note about a patch release (vX.Y.Z, Z > 0) to the Discord changelog channel.

Minor and major releases get a hand-written announcement with a ping, so this skips them unless --force is given.
The change list comes from the "What's Changed" section GitHub generates for the release (one line per merged PR).
The message is sent with Discord's SUPPRESS_NOTIFICATIONS flag and with mentions disabled, so it never pings anyone,
and a webhook message in an announcement channel is not crossposted to following servers unless someone publishes it.

    # Print the payload without posting:
    python3 -I -B Tools/ci/discord_patch_notes.py --repo RE-SS3D/SS3D --tag v0.26.1 --dry-run
    # Post (CI passes the webhook from the DISCORD_CHANGELOG_WEBHOOK secret):
    DISCORD_WEBHOOK_URL=... python3 -I -B Tools/ci/discord_patch_notes.py --repo RE-SS3D/SS3D --tag v0.26.1

GITHUB_TOKEN (or GH_TOKEN), when set, authenticates the release lookup. Stdlib only.
"""
import argparse
import json
import os
import re
import sys
import urllib.error
import urllib.request

USER_AGENT = "SS3D-release-notes (https://github.com/RE-SS3D/SS3D, 1.0)"
SUPPRESS_NOTIFICATIONS = 1 << 12
EMBED_COLOR = 0x4F8DD6
DESCRIPTION_LIMIT = 4096  # Discord's embed description cap.

TAG_RE = re.compile(r"^v(\d+)\.(\d+)\.(\d+)$")
# GitHub's generated notes: "* <title> by @<login> in https://github.com/<owner>/<repo>/pull/<n>"
CHANGE_RE = re.compile(r"^\*\s+(?P<title>.+?)\s+by\s+@(?P<author>[\w.\-\[\]]+)\s+in\s+(?P<url>https://\S+/pull/(?P<number>\d+))\s*$")


def is_patch_tag(tag):
    m = TAG_RE.match(tag)
    return bool(m) and int(m.group(3)) > 0


def parse_changes(body):
    """The PR lines of the release body's "What's Changed" section, in order."""
    changes = []
    in_section = False
    for line in body.splitlines():
        stripped = line.strip()
        if stripped.startswith("## "):
            in_section = stripped[3:].strip().lower() == "what's changed"
            continue
        if not in_section:
            continue
        m = CHANGE_RE.match(stripped)
        if m:
            changes.append(m.groupdict())
    return changes


def escape_markdown(text):
    """Keep PR titles literal: no accidental bold/italics/links, and no mentions."""
    text = re.sub(r"([\\*_`~|>\[\]])", r"\\\1", text)
    return text.replace("@", "@\u200b")


def describe(changes, limit=DESCRIPTION_LIMIT):
    """Bullet list of changes, cut at the embed limit with an "…and N more" line."""
    if not changes:
        return "Fixes and small improvements; see the release page for details."
    lines = []
    for i, c in enumerate(changes):
        line = f"• {escape_markdown(c['title'])} ([#{c['number']}]({c['url']}))"
        rest = len(changes) - i - 1
        tail = f"\n…and {rest} more" if rest else ""
        if len("\n".join(lines + [line])) + len(tail) > limit:
            lines.append(f"…and {len(changes) - i} more")
            break
        lines.append(line)
    return "\n".join(lines)


def build_payload(release, changes):
    tag = release["tag_name"]
    authors = sorted({c["author"] for c in changes if not c["author"].endswith("[bot]")}, key=str.lower)
    embed = {
        "title": f"SS3D {tag} — patch release",
        "url": release["html_url"],
        "description": describe(changes),
        "color": EMBED_COLOR,
        "footer": {"text": "Run the updater in your SS3D folder to get it"},
    }
    if release.get("published_at"):
        embed["timestamp"] = release["published_at"]
    if authors:
        embed["fields"] = [{"name": "Thanks to", "value": escape_markdown(", ".join(authors))[:1024], "inline": False}]
    return {
        "username": "SS3D Releases",
        "embeds": [embed],
        "flags": SUPPRESS_NOTIFICATIONS,
        "allowed_mentions": {"parse": []},
    }


def http_json(url, data=None, headers=None):
    req = urllib.request.Request(url, data=data, headers={"User-Agent": USER_AGENT, **(headers or {})})
    with urllib.request.urlopen(req, timeout=30) as resp:
        raw = resp.read()
    return json.loads(raw) if raw else None


def fetch_release(repo, tag):
    headers = {"Accept": "application/vnd.github+json"}
    token = os.environ.get("GITHUB_TOKEN") or os.environ.get("GH_TOKEN")
    if token:
        headers["Authorization"] = f"Bearer {token}"
    return http_json(f"https://api.github.com/repos/{repo}/releases/tags/{tag}", headers=headers)


def post(webhook, payload):
    body = json.dumps(payload).encode("utf-8")
    http_json(webhook, data=body, headers={"Content-Type": "application/json"})


def main(argv=None):
    ap = argparse.ArgumentParser(description=__doc__.split("\n\n")[0])
    ap.add_argument("--repo", required=True, help="owner/name holding the release")
    ap.add_argument("--tag", required=True, help="release tag, e.g. v0.26.1")
    ap.add_argument("--dry-run", action="store_true", help="print the payload, post nothing")
    ap.add_argument("--force", action="store_true", help="post for a minor/major tag too")
    args = ap.parse_args(argv)

    if not is_patch_tag(args.tag) and not args.force:
        print(f"{args.tag} is not a patch release (vX.Y.Z with Z > 0); minor and major get a hand-written post. Skipping.")
        return 0

    release = fetch_release(args.repo, args.tag)
    if release.get("prerelease") or release.get("draft"):
        print(f"{args.tag} is a prerelease or draft; skipping.")
        return 0
    payload = build_payload(release, parse_changes(release.get("body") or ""))

    if args.dry_run:
        print(json.dumps(payload, indent=2, ensure_ascii=False))
        return 0

    webhook = os.environ.get("DISCORD_WEBHOOK_URL", "").strip()
    if not webhook:
        print("::warning::DISCORD_WEBHOOK_URL is empty (secret DISCORD_CHANGELOG_WEBHOOK not set); no Discord post.")
        return 0
    try:
        post(webhook, payload)
    except urllib.error.HTTPError as e:
        print(f"::error::Discord webhook returned HTTP {e.code}: {e.read()[:500]!r}")
        return 1
    print(f"Posted {args.tag} to Discord.")
    return 0


if __name__ == "__main__":
    sys.exit(main())
