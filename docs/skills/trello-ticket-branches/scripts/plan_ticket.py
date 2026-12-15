#!/usr/bin/env python3
"""Plan a Trello title and Git branch from a freshly retrieved card object."""

import argparse
import json
import re
import sys
import unicodedata
from pathlib import Path
from urllib.parse import urlsplit


BOARD_ID = "68f7513d0c487322150af8c5"
CARD_PATH = re.compile(r"/c/([A-Za-z0-9]{8})(?:/([1-9][0-9]*)(?:-[^/]*)?)?/?")
PREFIX = re.compile(r"^\[([0-9]+)\]\s*")


def positive_number(value):
    if isinstance(value, bool) or not isinstance(value, (int, str)):
        raise ValueError("idShort must be a positive integer")
    if not re.fullmatch(r"[1-9][0-9]*", str(value)):
        raise ValueError("idShort must be a positive integer")
    return int(value)


def parse_url(value):
    if not isinstance(value, str):
        raise ValueError("Card URLs must be strings")
    parsed = urlsplit(value)
    match = CARD_PATH.fullmatch(parsed.path)
    if parsed.scheme != "https" or parsed.netloc != "trello.com" or not match:
        raise ValueError("Expected a canonical https://trello.com/c/... card URL")
    return match.group(1), int(match.group(2)) if match.group(2) else None


def plan_ticket(card, description=None):
    if not isinstance(card, dict):
        raise ValueError("Expected a single freshly retrieved Trello card object")
    nested_board = card.get("board") or {}
    if not isinstance(nested_board, dict):
        raise ValueError("Expected board metadata as an object")
    board_ids = [card.get("idBoard"), card.get("boardId"), nested_board.get("id")]
    board_ids = [value for value in board_ids if value is not None]
    if not board_ids or any(
        not isinstance(value, str) or value.rsplit("/", 1)[-1] != BOARD_ID
        for value in board_ids
    ):
        raise ValueError("Read the card and verify it belongs to the Laby automation board")
    card_id = card.get("id")
    if not isinstance(card_id, str) or not card_id:
        raise ValueError("The card's persistent ID is required")
    title = card.get("name")
    if not isinstance(title, str) or not title.strip():
        raise ValueError("A non-empty card title is required")

    links, numbers = set(), set()
    if card.get("shortLink") is not None:
        short_link = card["shortLink"]
        if not isinstance(short_link, str) or not re.fullmatch(r"[A-Za-z0-9]{8}", short_link):
            raise ValueError("Invalid card shortLink")
        links.add(short_link)
    for field in ("url", "shortUrl", "webUrl"):
        if card.get(field) is not None:
            link, number = parse_url(card[field])
            links.add(link)
            if number is not None:
                numbers.add(number)
    if card.get("idShort") is not None:
        numbers.add(positive_number(card["idShort"]))
    if len(links) != 1:
        raise ValueError("Card URL and shortLink identity are missing or conflicting")
    if len(numbers) != 1:
        raise ValueError("Read idShort or a fresh canonical full card URL; ticket numbers are missing or conflicting")
    ticket_id = numbers.pop()
    body = title.lstrip()
    while True:
        match = PREFIX.match(body)
        if not match:
            break
        if match.group(1) != str(ticket_id):
            raise ValueError("Title prefix conflicts with the verified ticket number; re-read the card")
        body = body[match.end():]
    if not body.strip():
        raise ValueError("The card title must contain text after its ticket prefix")

    source = body if description is None else description
    ascii_text = unicodedata.normalize("NFKD", source).encode("ascii", "ignore").decode("ascii")
    slug = re.sub(r"[^a-z0-9]+", "-", ascii_text.lower()).strip("-")[:60].rstrip("-")
    if not slug:
        raise ValueError("Provide a description containing ASCII letters or digits")
    normalised_title = f"[{ticket_id}] {body}"
    return {
        "ticketId": ticket_id,
        "cardId": card_id,
        "cardUrl": f"https://trello.com/c/{links.pop()}",
        "cardTitle": normalised_title,
        "renameNeeded": title != normalised_title,
        "branch": f"{ticket_id}/{slug}",
    }


def main():
    parser = argparse.ArgumentParser(description=__doc__)
    parser.add_argument("card_json", help="Path to a fresh card object's JSON, or - for stdin")
    parser.add_argument("--description", help="Concise change description; defaults to the unprefixed card title")
    args = parser.parse_args()
    try:
        raw = sys.stdin.read() if args.card_json == "-" else Path(args.card_json).read_text(encoding="utf-8-sig")
        plan = plan_ticket(json.loads(raw), args.description)
    except (OSError, ValueError) as error:
        parser.exit(2, f"Cannot prepare ticket: {error}\n")
    print(json.dumps(plan, ensure_ascii=False, indent=2))


if __name__ == "__main__":
    main()
