"""Body network state Phase 4 feel test (spike only, not for develop): open the editor as host and Player2 as the
client you play, then leave both running until you stop Play.

Usage (from the repo root, editor open, outside the agent Bash sandbox):
    artifacts/unity-mcp/venv/bin/python Testing/ui/prediction_feel.py

In the Player2 window: WASD walks the predicted walker (camera-relative), Caps Lock toggles run, [ and ] step the
simulated round trip (0/50/100/150/250/400 ms, starts at 150), K has the server shove the walker, J zeroes the
counters. Stop Play in the main editor when done; the clones are stopped with it.
"""
import asyncio
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import validate  # noqa: E402  (the same editor bridge validate.sh uses)


async def main():
    async def quiet(_message):
        pass

    async with validate.Client(validate.MCP_URL + "/mcp", timeout=120, log_handler=quiet) as client:
        editor = validate.Editor(client)
        await editor.connect()
        await editor.wait_ready()
        await editor.execute("return SS3D.Editor.Automation.MultiplayerPlayModeSmoke.Finish(true);")
        started = validate.time.time()
        error = await editor.execute(
            'return SS3D.Editor.Automation.MultiplayerPlayModeSmoke.Prepare("prediction-feel-host", "prediction-feel-client");')
        if error:
            sys.exit(f"MPPM prepare: {error}")

        async def launched():
            if validate.clone_processes() < 1:
                return None
            logs = [log for name, log in validate.clone_logs_by_name().items() if name.startswith("Player")]
            if not logs:
                return None
            for log in logs:
                try:
                    if log.stat().st_mtime < started or "Loaded scene" not in log.read_text(errors="replace"):
                        return None
                except OSError:
                    return None
            return True

        print("Launching Player2...", flush=True)
        await validate.wait_for(launched, 90, 420, "the Player2 clone to launch")
        await editor.execute('EditorApplication.EnterPlaymode(); return "entering";')
        print("Play started. Player2 embarks, then gets the walker (about 20-40 s). Stop Play in the editor when done.")


if __name__ == "__main__":
    asyncio.run(main())
