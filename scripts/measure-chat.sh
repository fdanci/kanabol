#!/bin/sh
# Measures the chat of a running Kanabol on the list of scripts/chat-questions.txt (docs/SPEC.md section 26.1),
# through its API, with the admin's account, as scripts/demo-data.sh does: every question in a conversation of its
# own, one marked "follows" in the conversation of the one before, as many times as asked, the whole list once
# each time. It writes a Markdown table to its output, the progress to its errors: how each try ended, its sources
# against the tasks expected, the searches and the figures asked for, the tokens and the time, then each question's
# tries together and the cost of the run, read from the cost calculator, by day, before and after it.
#
# Usage: KANABOL_ADMIN_PASSWORD=... scripts/measure-chat.sh [--times n] [--only 1,2,5] [--model id] [--search]
#          [--questions file] [url] > table.md
#   url          the Kanabol to measure, http://localhost:4200 by default; the API's own, :5200, works too
#   --times      how many times each question is asked, 3 by default (decided 2026-12-05), at most 10
#   --only       only these questions, by number; one that follows another needs that one too
#   --model      the chat model of each new conversation, by id, which needs chat.choose_model; the default
#                model otherwise
#   --search     the trial search alone, with no chat model: the distances of the tasks expected against the
#                others', for the distance threshold (section 26.8). It costs only each question's vector
#   KANABOL_ADMIN_EMAIL  the admin's email, admin@kanabol.local by default
#   KANABOL_CACERT       the certificate of a server whose own isn't trusted, as scripts/make-certs.sh makes it
#
# It reads no key: the API it talks to calls the models, with its own, so a run on a Kanabol with the real models
# costs real money, about 0.8 dollars a run of the whole list on Sonnet 5.5, and on the checks' stand-ins nothing.
# The conversations it makes stay in the admin's list, to be read. It needs Node 22 or later, and prints no password.

set -u

here=$(dirname "$0")
if ! command -v node >/dev/null 2>&1; then
  echo "measure-chat.sh: it needs Node 22 or later" >&2
  exit 2
fi
if [ -n "${KANABOL_CACERT:-}" ]; then
  NODE_EXTRA_CA_CERTS=$KANABOL_CACERT
  export NODE_EXTRA_CA_CERTS
fi
exec node "$here/measure-chat.mjs" "$@"
