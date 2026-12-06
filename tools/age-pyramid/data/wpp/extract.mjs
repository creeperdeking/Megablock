import { createReadStream } from "node:fs";
import { createGunzip } from "node:zlib";
import { createInterface } from "node:readline";

const file = process.argv[2];
const years = new Set((process.argv[3] ?? "1950,1980,2000,2020,2023,2060").split(","));
const input = createReadStream(file).pipe(createGunzip());
const lines = createInterface({ input });
let header = null;
let count = 0;
for await (const line of lines) {
  if (!header) {
    header = line.split(",");
    console.log("HEADER", header.join("|"));
    continue;
  }
  if (!line.includes("United States of America")) continue;
  const cols = line.split(",");
  const time = cols[header.indexOf("Time")] ?? cols[header.indexOf("Year")];
  if (years.size && !years.has(String(time))) continue;
  count += 1;
  if (count <= 80) console.log(cols.join("|"));
}
console.log("ROWS", count);
