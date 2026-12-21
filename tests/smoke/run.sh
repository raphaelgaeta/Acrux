#!/usr/bin/env bash
# Smoke test for the CLI: runs every command over small fixtures and compares
# the output, exit codes included, with expected.txt.
#   tests/smoke/run.sh <acrux binary>            exit 0 = same output
#   tests/smoke/run.sh <acrux binary> --update   rewrites expected.txt (review the diff!)
# Needs sqlite3 (builds banco.db from banco.sql).
set -uo pipefail

[[ $# -ge 1 ]] || { echo "usage: $0 <acrux binary> [--update]" >&2; exit 2; }
acrux=$(realpath "$1")
here=$(cd "$(dirname "$0")" && pwd)
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT

cp "$here"/fixtures/{vendas.csv,eua.csv,tipos.parquet,planilha.xlsx,mistura.xlsx} "$work"
sqlite3 "$work/banco.db" < "$here/fixtures/banco.sql"
# Windows-1252, the way Excel's plain "CSV" saves it (kept out of git as bytes)
printf 'cidade;valor\nS\xe3o Paulo;1,5\nA\xe7ail\xe2ndia;2\n' > "$work/ansi.csv"
# where the header is and what separates the fields: an empty line on top (a
# user's export; the separator fell to ',' and every row came as one field),
# Excel's sep= line, and commas inside header names
printf '\r\n"cidade";"uf";"id"\r\n"Itaituba";"PA";1110473553\r\n"Belém";"PA";22\r\n' > "$work/vazia.csv"
printf 'sep=;\n"produto";"valor"\n"Café";32,9\n"Açaí";10,5\n' > "$work/excel_sep.csv"
printf '"nome, sobrenome, apelido";"idade"\n"Ana";30\n"Bia";25\n' > "$work/virgulas.csv"
# a row the parser can't read: the error in one line, with the separator used
printf '"a";"b"\n"x";"y"\n"z"z;1\n' > "$work/quebrado.csv"
# a column whose type turns after the 10,000-row sample, with a decimal comma
# the first lines didn't show: the read is retried with a larger sample
awk 'BEGIN { print "id;x"; for (i = 0; i < 12000; i++) print i ";" (i == 11000 ? "8,1" : i) }' > "$work/tarde.csv"
# the format comes from the bytes, not the name
cp "$work/vendas.csv" "$work/sem_extensao"
cp "$work/banco.db" "$work/dados.csv"

# zoned times are shown in the local zone. .NET on Windows ignores TZ: there
# the system zone must be E. South America Standard Time (CI sets it, tzutil)
export TZ=America/Sao_Paulo
unset ACRUX_DEBUG
cd "$work" || exit 1

# Masked: the filter header (holds the current time) and the temp folder in
# error messages, also in its Windows form under Git Bash (C:\…\tmp.x\file),
# found by the folder's own name: the runner's TEMP is an 8.3 short path
# (RUNNER~1) and .NET prints the long one. Everything else must match.
base=$(basename "$work" | sed 's/[.]/\\./g')
masks=(-e 's/^from .* to .* \(--last/from <since> to <now> (--last/' -e "s|$work|<work>|g"
       -e "s|[A-Za-z]:\\\\[^']*\\\\$base\\\\|<work>/|g"
       -e 's|e\.g\. \.\\|e.g. ./|')   # convert's suggested name, with Windows' own separator
# A CSV is written in the regional format (CsvConvention): pt-BR, given to
# acrux alone, so the script's own tools keep theirs. .NET on Windows ignores
# LANG: there the system's format must be pt-BR (CI sets it, Set-Culture).
run() {
    printf '$ acrux %s\n' "$*"
    env -u LC_ALL -u LC_MESSAGES -u LC_NUMERIC LANG=pt_BR.UTF-8 "$acrux" "$@" 2>&1 | tr -d '\r' | sed -E "${masks[@]}"
    printf '[exit %d]\n\n' "${PIPESTATUS[0]}"
}
# a file convert wrote: its first three bytes (the BOM) and its text
show() {
    printf -- '--- %s, first bytes:%s\n' "$1" "$(head -c3 "$1" | od -An -tx1)"
    tail -c +4 "$1" | tr -d '\r'
    printf '\n'
}

{
    for f in vendas.csv eua.csv ansi.csv sem_extensao tipos.parquet planilha.xlsx banco.db dados.csv; do
        run type "$f"
    done
    for f in vendas.csv eua.csv ansi.csv tipos.parquet planilha.xlsx banco.db; do
        run schema "$f"
        run rows "$f"
    done
    run columns banco.db
    run head vendas.csv
    run head eua.csv
    run head ansi.csv
    run head vazia.csv
    run schema excel_sep.csv
    run head virgulas.csv
    run head quebrado.csv
    run schema tarde.csv
    run rows tarde.csv --where x=8.1
    # an xlsx whose types turn after row 100: they come from the whole sheet
    run schema mistura.xlsx
    run values mistura.xlsx t --contains b
    run head tipos.parquet -n 3
    run head banco.db -n 2
    run column banco.db data -n 3
    run column vendas.csv Produto
    run filter banco.db data --last "100 years"
    run filter vendas.csv produto --last "1 day"
    run filter banco.db data --last "1 parsec"
    # values and --where: same column repeated = OR, another column = AND,
    # an empty value = null; matched as the text `values` prints
    run values vendas.csv produto
    run values vendas.csv produto --where produto=Café --where produto=Açaí
    run values vendas.csv produto --contains CA
    run values vendas.csv produto --contains ÇAÍ
    run values tipos.parquet texto --contains A -n 1
    run rows vendas.csv --contains x
    run values tipos.parquet i64      # numbers still sort as text
    run values tipos.parquet i8 -n 1  # null sorts first: the list must still say it was cut
    run values banco.db titulo
    run values banco.db canal_id --where "texto=Café em grão 1 kg"
    run rows vendas.csv --where produto=Café --where valor=32.9
    run rows tipos.parquet --where i8= --where i8=1
    run rows banco.db --where canal_id=1
    run values banco.db Titulo
    run values banco.db titulo --where msg_id=1
    run rows vendas.csv --where produto
    run head nao_existe.csv
    run head vendas.csv -n 0
    # convert: one sheet or table per output, to parquet or to a CSV in the
    # regional format (here pt-BR: ';', decimal comma, UTF-8 with BOM)
    run convert vendas.csv --to parquet --output convertido.parquet
    run schema convertido.parquet
    run convert convertido.parquet --to parquet --output outro.parquet
    run convert vendas.csv --to parquet --output vendas.csv
    run convert vendas.csv --to parquet --output .
    run convert vendas.csv --to json --output vendas.json
    run convert vendas.csv --to parquet
    run convert planilha.xlsx --to parquet --output planilha.parquet
    run convert planilha.xlsx --to parquet --output planilha.parquet --table estoque
    run head planilha.parquet
    run convert banco.db --to parquet --output banco.parquet --table nada
    run convert vendas.csv --to parquet --output vendas.parquet --table vendas
    run convert vendas.csv --to csv --output saida.csv
    show saida.csv
    run schema saida.csv
    run convert ansi.csv --to csv --output ansi_utf8.csv
    show ansi_utf8.csv
    run convert banco.db --to csv --output mensagens.csv --table mensagens   # zoned: local time
    show mensagens.csv
    run convert convertido.parquet --to csv --output de_parquet.csv
    show de_parquet.csv
    run convert tipos.parquet --to csv --output tipos.csv                    # binary, list, duration
    # convert --where: only the rows that pass, compared as text as in rows;
    # to parquet, in the CLI started again with 2 threads (ParquetExport)
    run convert vendas.csv --to csv --output dois.csv --where produto=Café --where produto=Açaí
    show dois.csv
    run convert vendas.csv --to csv --output nenhum.csv --where produto=Nada  # the header alone
    show nenhum.csv
    run convert convertido.parquet --to parquet --output cafe.parquet --where produto=Café
    run head cafe.parquet
    run convert vendas.csv --to parquet --output x.parquet --where Produto=Café   # no such column
    # a wide file's CSV goes in slices of rows, each on the end of the file:
    # forced to 2 and 1 rows here, the output must be the one above
    ACRUX_CSV_SLICE_ROWS=2 run convert vendas.csv --to csv --output fatias.csv
    show fatias.csv
    ACRUX_CSV_SLICE_ROWS=1 run convert vendas.csv --to csv --output fatias2.csv --where produto=Café --where produto=Açaí
    show fatias2.csv
    # open gui starts the window app, which only some installs have (the .deb
    # test does): only what doesn't depend on it is tested here
    run open gui nao_existe.csv
    run open gui nao_existe.csv --filter
    run open tui vendas.csv
} > "$work/actual.txt"

if [[ ${2:-} == --update ]]; then
    cp "$work/actual.txt" "$here/expected.txt"
    echo "expected.txt rewritten: review it with git diff"
    exit 0
fi
diff -u "$here/expected.txt" "$work/actual.txt" && echo "smoke test: ok"
