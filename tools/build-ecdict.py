"""Builds data/ecdict-lite.tsv.gz from ECDICT's ecdict.csv (https://github.com/skywind3000/ECDICT, MIT).

Usage:  python -I tools/build-ecdict.py path/to/ecdict.csv data/ecdict-lite.tsv.gz

Keeps single words that are common (BNC/COCA frequency, exam tag, Collins stars or Oxford 3000)
or marked as technical vocabulary, plus common phrases of up to three words. Inflected forms of
kept words that have no entry of their own become pointers to their base word.

Output: one UTF-8 line per key, sorted by lower-cased key (ordinal), tab separated:
    word <TAB> phonetic <TAB> translation <TAB> exchange      (entry; translation keeps ECDICT's literal \\n)
    word <TAB> @base                                         (inflected form -> base word)
"""
import csv, gzip, re, sys

TECH = ("[计]", "[医]", "[化]", "[物]", "[电]", "[数]", "[经]", "[生]")
WORD = re.compile(r"^[A-Za-z][A-Za-z'\-]*( [A-Za-z][A-Za-z'\-]*){0,2}$")
FORMS = set("pdi3srt")  # past, past participle, -ing, 3rd person, plural, comparative, superlative


def nonzero(value):
    return value not in ("", "0")


def main(source, target):
    entries, pending = {}, []
    with open(source, encoding="utf-8", newline="") as f:
        for row in csv.DictReader(f):
            word, translation = row["word"], (row["translation"] or "").strip()
            if not translation or not WORD.match(word):
                continue
            common = nonzero(row["bnc"]) or nonzero(row["frq"]) or bool(row["tag"]) or nonzero(row["collins"]) or nonzero(row["oxford"])
            technical = any(mark in translation for mark in TECH)
            if not (common or (technical and " " not in word)):
                continue
            fields = [word, row["phonetic"] or "", translation, row["exchange"] or ""]
            entries[word] = "\t".join(value.replace("\t", " ").replace("\r", "").replace("\n", "\\n") for value in fields)
            pending.append((word, row["exchange"] or ""))
    keys = {word.lower() for word in entries}
    pointers = {}
    for word, exchange in pending:
        for part in exchange.split("/"):
            kind, _, form = part.partition(":")
            if kind in FORMS and form and WORD.match(form) and form.lower() not in keys and form.lower() not in pointers:
                pointers[form.lower()] = form + "\t@" + word
    lines = list(entries.values()) + list(pointers.values())
    lines.sort(key=lambda line: (line.split("\t", 1)[0].lower(), line))
    with open(target, "wb") as file, gzip.GzipFile(fileobj=file, mode="wb", compresslevel=9, mtime=0) as out:
        out.write(("\n".join(lines) + "\n").encode("utf-8"))
    print(f"{len(entries)} entries, {len(pointers)} inflection pointers -> {target}")


if __name__ == "__main__":
    main(sys.argv[1], sys.argv[2])
