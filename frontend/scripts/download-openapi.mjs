// Downloads the backend's OpenAPI document (the API must be running, Development) into openapi/rentcar.json.
// The snapshot is committed, so `npm run build` does not need the backend; regenerate after a backend change:
//   npm run api:generate            (API at http://localhost:5144)
//   API_URL=http://host:port npm run api:generate
import { writeFile } from 'node:fs/promises'

const base = process.env.API_URL ?? 'http://localhost:5144'
const url = `${base}/openapi/v1.json`

let response
try {
  response = await fetch(url)
} catch (error) {
  console.error(`Cannot reach ${url} - start the backend first (dotnet run --project src/RentCar.Api).\n${error}`)
  process.exit(1)
}
if (!response.ok) {
  console.error(`${url} answered ${response.status}`)
  process.exit(1)
}

const document = await response.json()
await writeFile(new URL('../openapi/rentcar.json', import.meta.url), JSON.stringify(document, null, 2) + '\n')
console.log(`OpenAPI ${document.info?.version ?? ''}: ${Object.keys(document.paths).length} paths saved to openapi/rentcar.json`)
