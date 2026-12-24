"""Keeps Whisper loaded. Reads one line of base64 (16 kHz float32) per request, writes one JSON line back.

Everything runs on this Mac from the already downloaded model.
"""
import base64
import json
import os
import sys
import time

os.environ["HF_HUB_OFFLINE"] = "1"
out = os.fdopen(os.dup(1), "w", buffering=1)
os.dup2(2, 1)  # Library prints must not mix with the replies.

import mlx.core as mx  # noqa: E402
import mlx_whisper  # noqa: E402
import numpy as np  # noqa: E402
from mlx_whisper.tokenizer import get_tokenizer  # noqa: E402

# Freed memory goes back to the Mac instead of waiting for the next sentence.
mx.set_cache_limit(128 * 1024 * 1024)
MODEL = "mlx-community/whisper-large-v3-turbo"
# Whisper copies the style of its prompt: Turkish sentences that keep English terms in English.
# Unclear sound can come out as a sentence from here, so never put close, delete or send in it.
LANGUAGE = os.environ.get("OTAG_LANG", "tr")
PROMPT = (
    "Open Claude. Scroll down a bit, go up. Open it in a new tab. Open Teams, write a message to the team. "
    "Add a comment to the merge request, the pipeline failed, rebase the branch and push it. "
    "Test the speech to text module, check the deploy, Claude Code, GitHub, Chrome."
) if LANGUAGE == "en" else (
    "Claude'u aç. Biraz aşağı in, yukarı çık. Yeni bir tab'da aç. "
    "Teams'i aç, ekibe mesaj yaz. Merge request'e comment ekle, pipeline fail olmuş, "
    "branch'i rebase edip push'la. Speech to text modülünü test et, deploy'u kontrol et, "
    "Mouse'uma bak, cursor'uma bak, imlecime bak. Claude Code, GitHub, Chrome."
)
# Whisper invents these from silence; they come from its subtitle training data.
INVENTED = ("altyazı m.k", "izlediğiniz için teşekkür", "abone ol", "altyazılar",
            "thanks for watching", "thank you for watching", "please subscribe", "subtitles by")

# The user speaks Turkish and English. Every piece of text with a letter from neither is ruled out.
LETTERS = set("abcçdefgğhıijklmnoöpqrsştuüvwxyzâîûABCÇDEFGĞHIİJKLMNOÖPQRSŞTUÜVWXYZÂÎÛ"
              "0123456789 .,;:!?'\"’“”-_/()&%+@#*=…$€₺\n")
_tokens = get_tokenizer(True, num_languages=100, language=LANGUAGE, task="transcribe")
# "\ufffd" marks half of a longer letter, such as ş; those pieces must stay.
FOREIGN = [t for t in range(_tokens.eot)
           if "\ufffd" not in (piece := _tokens.decode([t])) and not LETTERS.issuperset(piece)]


def transcribe(audio, prompt):
    """Returns the text and how sure Whisper is: 0 is certain, below about -0.3 it is mostly made up."""
    result = mlx_whisper.transcribe(
        audio, path_or_hf_repo=MODEL, language=LANGUAGE, temperature=0.0,
        initial_prompt=prompt, condition_on_previous_text=False, without_timestamps=True, verbose=None,
        suppress_tokens=[-1, *FOREIGN],
    )
    sure = min((s["avg_logprob"] for s in result["segments"]), default=-9.0)
    text = result["text"].strip()
    invented = any(p in text.lower() for p in INVENTED)
    return ("" if invented or prompt.startswith(text[:40]) and len(text) > 40 else text), round(sure, 2)


prompt = PROMPT
extra = os.path.join(os.path.dirname(os.path.abspath(__file__)), "words.txt")
if os.path.exists(extra):
    words = [w.strip() for w in open(extra, encoding="utf-8") if w.strip() and not w.startswith("#")]
    prompt += " " + ", ".join(words) + "."

transcribe(np.zeros(16000, dtype=np.float32), prompt)
out.write(json.dumps({"ready": True}) + "\n")
for line in sys.stdin:
    start = time.time()
    try:
        text, sure = transcribe(np.frombuffer(base64.b64decode(line), dtype=np.float32), prompt)
        out.write(json.dumps({"text": text, "sure": sure, "seconds": round(time.time() - start, 3)}) + "\n")
    except Exception as error:  # Keep serving; the caller falls back to the system recognizer.
        out.write(json.dumps({"error": str(error)}) + "\n")
