#!/usr/bin/env python3
"""discord_patch_notes.py posts only patch releases, lists their PRs, and never pings.

    python3 -I -B Tools/ci/test_discord_patch_notes.py
"""
import importlib.util
import unittest
from pathlib import Path

HERE = Path(__file__).resolve().parent
spec = importlib.util.spec_from_file_location("discord_patch_notes", HERE / "discord_patch_notes.py")
notes = importlib.util.module_from_spec(spec)
spec.loader.exec_module(notes)

BODY = """Built from `f2f623c`.
**Release v0.26.1** (patch bump).

## What's Changed
* Clean up errors logged when leaving Play Mode by @LightVelox in https://github.com/RE-SS3D/SS3D/pull/1851
* Speech: *turned* backs no longer garble @everyone chat by @henkhooft in https://github.com/RE-SS3D/SS3D/pull/1854
* Bump a thing by @dependabot[bot] in https://github.com/RE-SS3D/SS3D/pull/1860

## New Contributors
* @someone made their first contribution in https://github.com/RE-SS3D/SS3D/pull/1700

**Full Changelog**: https://github.com/RE-SS3D/SS3D/compare/v0.26.0...v0.26.1
"""

RELEASE = {"tag_name": "v0.26.1", "html_url": "https://github.com/RE-SS3D/SS3D/releases/tag/v0.26.1",
           "published_at": "2026-12-17T06:48:18Z", "body": BODY}


class TagTests(unittest.TestCase):
    def test_only_nonzero_patch_tags_count(self):
        self.assertTrue(notes.is_patch_tag("v0.26.1"))
        self.assertFalse(notes.is_patch_tag("v0.26.0"))
        self.assertFalse(notes.is_patch_tag("v1.0.0"))
        self.assertFalse(notes.is_patch_tag("develop-nightly"))

    def test_minor_tag_posts_nothing_without_force(self):
        self.assertEqual(notes.main(["--repo", "x/y", "--tag", "v0.27.0", "--dry-run"]), 0)


class ParseTests(unittest.TestCase):
    def test_reads_only_whats_changed(self):
        changes = notes.parse_changes(BODY)
        self.assertEqual([c["number"] for c in changes], ["1851", "1854", "1860"])
        self.assertEqual(changes[2]["author"], "dependabot[bot]")


class PayloadTests(unittest.TestCase):
    def setUp(self):
        self.payload = notes.build_payload(RELEASE, notes.parse_changes(BODY))
        self.embed = self.payload["embeds"][0]

    def test_is_silent_and_pings_no_one(self):
        self.assertEqual(self.payload["flags"], 1 << 12)
        self.assertEqual(self.payload["allowed_mentions"], {"parse": []})
        self.assertNotIn("@everyone", self.embed["description"])

    def test_titles_are_literal_and_linked(self):
        self.assertIn(r"\*turned\*", self.embed["description"])
        self.assertIn("([#1851](https://github.com/RE-SS3D/SS3D/pull/1851))", self.embed["description"])

    def test_thanks_skips_bots(self):
        self.assertEqual(self.embed["fields"][0]["value"], "henkhooft, LightVelox")

    def test_long_lists_are_cut_under_the_limit(self):
        many = [{"title": "x" * 80, "number": str(n), "url": f"https://g/pull/{n}", "author": "a"} for n in range(200)]
        text = notes.describe(many)
        self.assertLessEqual(len(text), notes.DESCRIPTION_LIMIT)
        self.assertRegex(text.splitlines()[-1], r"^…and \d+ more$")

    def test_empty_list_still_says_something(self):
        self.assertIn("release page", notes.describe([]))


if __name__ == "__main__":
    unittest.main()
