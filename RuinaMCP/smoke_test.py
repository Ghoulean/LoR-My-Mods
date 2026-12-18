#!/usr/bin/env python3
"""Smoke test for the RuinaMCP mod: talks MCP (Streamable HTTP) to the running game with only the stdlib.

Usage:
    python smoke_test.py                 # initialize, list tools, print get_game_state
    python smoke_test.py --autoplay      # also play the current reception on autopilot, exercising every tool
    python smoke_test.py --call play_card '{"librarian_id": 3, "die": 0, "page_handle": 12, "target_id": 7, "target_die": 0}'

--autoplay is a test driver, not a strategy: it puts each librarian's first playable page on each die, aimed
at the first legal target, picks the first emotion/E.G.O option, and stops when the reception ends or a
human is needed (dialogue, popup).
"""

import argparse
import http.client
import json
import sys

DEFAULT_PORT = 47470


class Client:
    def __init__(self, port):
        self.conn = http.client.HTTPConnection("127.0.0.1", port, timeout=400)
        self.next_id = 1

    def rpc(self, method, params=None, notify=False):
        msg = {"jsonrpc": "2.0", "method": method}
        if params is not None:
            msg["params"] = params
        if not notify:
            msg["id"] = self.next_id
            self.next_id += 1
        self.conn.request("POST", "/mcp", json.dumps(msg),
                          {"Content-Type": "application/json", "Accept": "application/json, text/event-stream"})
        resp = self.conn.getresponse()
        body = resp.read().decode("utf-8")
        if notify:
            return None
        data = json.loads(body)
        if "error" in data:
            raise RuntimeError(f"{method}: {data['error']}")
        return data["result"]

    def call(self, name, args=None):
        result = self.rpc("tools/call", {"name": name, "arguments": args or {}})
        texts = [c["text"] for c in result["content"] if c["type"] == "text"]
        if result.get("isError"):
            raise ToolError(name, texts[0] if texts else "(no message)")
        if texts:
            try:
                return json.loads(texts[0])
            except ValueError:
                return texts[0]
        return result["content"]


class ToolError(Exception):
    def __init__(self, tool, message):
        super().__init__(f"{tool}: {message}")
        self.message = message


def assign_cards(client, state):
    battle = state["battle"]
    for lib in battle["librarians"]:
        if lib.get("dead") or lib.get("staggered") or not lib.get("controllable", True):
            continue
        for die in lib["speed_dice"]:
            if die.get("page") or die["broken"] or not die.get("controllable", True):
                continue
            # Re-read: light and hand change after each page.
            fresh = next(l for l in client.call("get_game_state")["battle"]["librarians"] if l["id"] == lib["id"])
            for page in fresh["hand"]:
                if not page.get("playable") or not page.get("target_ids") or page["range"] == "Instance":
                    continue
                target_id = page["target_ids"][0]
                target = next(u for u in battle["librarians"] + battle["enemies"] if u["id"] == target_id)
                for target_die in range(len(target["speed_dice"])):
                    try:
                        r = client.call("play_card", {"librarian_id": lib["id"], "die": die["die"], "page_handle": page["handle"],
                                                      "target_id": target_id, "target_die": target_die})
                        print(f"  {lib['name']} die {die['die']}: {page['name']} -> {target['name']} die {target_die} {r}")
                        break
                    except ToolError as e:
                        print(f"  (rejected: {e.message})")
                else:
                    continue
                break


def autoplay(client):
    while True:
        state = client.call("wait_for_input", {"timeout_seconds": 120})
        awaiting = state["awaiting"]
        print(f"awaiting={awaiting} scene={state.get('battle', {}).get('scene_number')}")
        if state.get("timed_out"):
            print("Timed out waiting; still busy?")
            continue
        if awaiting == "roll_speed_dice":
            client.call("roll_speed_dice")
        elif awaiting == "assign_cards":
            assign_cards(client, state)
            client.call("start_combat")
        elif awaiting == "choose_emotion_card":
            option = state["battle"]["choice"]["options"][0]
            args = {"index": 0}
            if option["applies_to"] == "SelectOne":
                args["target_id"] = next(l["id"] for l in state["battle"]["librarians"] if not l.get("dead"))
            print("  picking", option["name"], client.call("choose_emotion_card", args))
        elif awaiting == "choose_emotion_target":
            client.call("choose_emotion_target", {"librarian_id": state["battle"]["choice"]["valid_librarian_ids"][0]})
        elif awaiting == "choose_floor_ego":
            print("  picking", state["battle"]["choice"]["options"][0].get("name"), client.call("choose_floor_ego", {"index": 0}))
        else:
            print("Stopping:", state["hint"])
            return


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--port", type=int, default=DEFAULT_PORT)
    parser.add_argument("--autoplay", action="store_true")
    parser.add_argument("--call", nargs="+", metavar=("TOOL", "JSON_ARGS"))
    args = parser.parse_args()

    client = Client(args.port)
    init = client.rpc("initialize", {"protocolVersion": "2025-06-18", "capabilities": {},
                                     "clientInfo": {"name": "smoke_test", "version": "1"}})
    client.rpc("notifications/initialized", notify=True)
    print("server:", init["serverInfo"], "protocol:", init["protocolVersion"])
    print("tools:", [t["name"] for t in client.rpc("tools/list")["tools"]])

    if args.call:
        tool_args = json.loads(args.call[1]) if len(args.call) > 1 else {}
        print(json.dumps(client.call(args.call[0], tool_args), indent=2, ensure_ascii=False))
    elif args.autoplay:
        autoplay(client)
    else:
        print(json.dumps(client.call("get_game_state"), indent=2, ensure_ascii=False))


if __name__ == "__main__":
    try:
        main()
    except ConnectionRefusedError:
        sys.exit(f"Nothing is listening. Is the game running with the RuinaMCP mod enabled? See Player.log for [RuinaMCP] lines.")
