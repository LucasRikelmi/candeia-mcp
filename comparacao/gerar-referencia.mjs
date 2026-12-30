// Gera referencia.jsonl: endereços sorteados do índice publicado e a resposta do candeia no Node.
// O teste em C# refaz as mesmas consultas e exige JSON idêntico.
//
//   node comparacao/gerar-referencia.mjs
import { writeFileSync } from "node:fs";
import { gunzipSync } from "node:zlib";
import { criarGeocodificador } from "../src/CandeiaMcp/candeia/index.js";

const BASE = process.env.CANDEIA_BASE ?? "https://dados.lucasrikelmi.dev/cnefe2022/v1/";
const POR_MUNICIPIO = 20; // cada endereço vira 3 consultas
const ALVOS = [
  ["GO", "5221403", "5221403.json.gz"],         // Trindade, arquivo único
  ["AC", "1200203", "1200203.json.gz"],         // Cruzeiro do Sul, vias rurais
  ["TO", "1721000", "1721000/f000.json.gz"],    // Palmas, quadra e lote
  ["DF", "5300108", "5300108/f000.json.gz"],    // Brasília, endereço sem rua
  ["GO", "5208707", "5208707/f000.json.gz"],    // Goiânia, fatiado
];

const guardados = new Map();
const baixar = async (url) => {
  if (!guardados.has(url)) {
    const r = await fetch(url, { headers: { "User-Agent": "candeia-mcp/0.1" } });
    if (!r.ok) throw new Error(`${url}: ${r.status}`);
    guardados.set(url, new Uint8Array(await r.arrayBuffer()));
  }
  return guardados.get(url);
};
const geo = criarGeocodificador({ base: BASE, fetch: async (u) => new Response(await baixar(u)) });

let semente = 20261229;
const sorteio = (n) => { semente = (semente * 1103515245 + 12345) % 2147483648; return Math.floor((semente / 2147483648) * n); };
const comErro = (s) => { const i = s.length >> 1; return s.slice(0, i) + s.slice(i + 1); };

const linhas = [];
for (const [uf, cod, arquivo] of ALVOS) {
  const bruto = Buffer.from(await baixar(`${BASE}${uf}/${arquivo}`));
  const dic = JSON.parse(bruto[0] === 0x1f ? gunzipSync(bruto) : bruto);
  const vias = Object.keys(dic).sort();
  for (let i = 0; i < POR_MUNICIPIO; i++) {
    const via = vias[sorteio(vias.length)];
    const e = dic[via][sorteio(dic[via].length)];
    const fim = [e.n && e.n !== "0" ? e.n : null, e.q && `Qd ${e.q}`, e.l && `Lt ${e.l}`].filter(Boolean).join(" ");
    const completo = [`${e.tp ?? ""} ${via}`.trim(), fim].filter(Boolean).join(", ");
    for (const [endereco, bairro, cep] of [
      [completo, e.b ?? "", e.c ?? ""],
      [completo, "", ""],
      [comErro(`${e.tp ?? ""} ${via}`.trim()), e.b ?? "", e.c ?? ""],
    ]) {
      const resposta = await geo.geocodificar(endereco, { municipio: cod, bairro, cep });
      linhas.push(JSON.stringify({ endereco, municipio: cod, bairro, cep, resposta: JSON.stringify(resposta) }));
    }
  }
}

// Casos fixos, fora do sorteio: o que mudou de comportamento na 1.3.0 e na 1.3.1.
for (const [municipio, endereco] of [
  ["5208707", "BR 153, KM 540"], ["5208707", "BR 153 KM 25,5"], ["5221403", "Rodovia BR 060 KM 19"],
  ["5221403", "BR 060 KM 19"], ["5208707", "BR 153 KM 540"],
  ["5208707", "Rua T 37 Casa 20"], ["5208707", "Rua T 37, 20"], ["5208707", "Rua 15 Casa 20"],
  ["5208707", "Rua Constructor, 20"], ["5221403", "Rua Constructor, 20"],
  ["5208707", "Rua C-2, 100"], ["5208707", "Rua XV de Novembro"], ["5208707", "Rua Quinze de Novembro"],
  ["5208707", "Avenida T-63, 1200"],
]) {
  const resposta = await geo.geocodificar(endereco, { municipio, bairro: "", cep: "" });
  linhas.push(JSON.stringify({ endereco, municipio, bairro: "", cep: "", resposta: JSON.stringify(resposta) }));
}
writeFileSync(new URL("./referencia.jsonl", import.meta.url), linhas.join("\n") + "\n");
console.log(`${linhas.length} consultas gravadas`);
