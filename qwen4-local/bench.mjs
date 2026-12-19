// Mesure la vitesse du serveur local : node bench.mjs [port]
const url = `http://127.0.0.1:${process.argv[2] ?? 8099}/v1/chat/completions`
const filler = Array.from({ length: 900 }, (_, i) => `function f${i}(a, b) { return a * ${i} + b - ${i % 7} }`).join('\n')
const cases = [
  ['court', 'Écris une classe LRU cache en TypeScript avec ses tests.', 600],
  ['long', `${filler}\n\nRésume ce fichier puis écris une fonction qui appelle f1 à f5.`, 400],
]
for (const [name, content, max_tokens] of cases) {
  const r = await fetch(url, { method: 'POST', headers: { 'content-type': 'application/json' }, body: JSON.stringify({ messages: [{ role: 'user', content }], max_tokens }) })
  const j = await r.json()
  if (!r.ok) throw new Error(JSON.stringify(j))
  const t = j.timings
  console.log(`${name}: lecture ${t.prompt_n} tok à ${t.prompt_per_second.toFixed(0)} t/s | génération ${t.predicted_n} tok à ${t.predicted_per_second.toFixed(1)} t/s`)
}
