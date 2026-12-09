import fs from "node:fs";
import path from "node:path";
import { fileURLToPath } from "node:url";
import react from "@vitejs/plugin-react";
import type { Connect, Plugin, ViteDevServer } from "vite";
import { defineConfig } from "vite";

const root = path.dirname(fileURLToPath(import.meta.url));
const dataRoot = path.resolve(root, "../data");
const schedules = path.resolve(root, "../tools/age-pyramid/src/usSchedules.json");

function inside(parent: string, child: string): boolean {
  const relative = path.relative(parent, child);
  return relative === "" || (!relative.startsWith("..") && !path.isAbsolute(relative));
}

function sendFile(res: Connect.ServerResponse, file: string): void {
  const body = fs.readFileSync(file);
  const type = file.endsWith(".json")
    ? "application/json"
    : file.endsWith(".bin")
      ? "application/octet-stream"
      : "application/octet-stream";
  res.statusCode = 200;
  res.setHeader("Content-Type", type);
  res.end(body);
}

function readBody(req: Connect.IncomingMessage): Promise<Buffer> {
  return new Promise((resolve, reject) => {
    const chunks: Buffer[] = [];
    req.on("data", (chunk: Buffer) => chunks.push(chunk));
    req.on("end", () => resolve(Buffer.concat(chunks)));
    req.on("error", reject);
  });
}

function dataPlugin(): Plugin {
  const attach = (server: ViteDevServer) => {
    server.middlewares.use(async (req, res, next) => {
      const url = new URL(req.url ?? "/", "http://localhost");
      if (url.pathname === "/schedules/usSchedules.json" && req.method === "GET") {
        sendFile(res, schedules);
        return;
      }
      if (!url.pathname.startsWith("/data/")) {
        next();
        return;
      }
      const relative = decodeURIComponent(url.pathname.slice("/data/".length));
      const file = path.resolve(dataRoot, relative);
      if (!inside(dataRoot, file)) {
        res.statusCode = 403;
        res.end("Outside the data folder.");
        return;
      }
      if (req.method === "GET") {
        if (!fs.existsSync(file)) {
          res.statusCode = 404;
          res.end("Missing.");
          return;
        }
        if (fs.statSync(file).isDirectory()) {
          const names = fs
            .readdirSync(file)
            .filter((name) => name.endsWith(".json"))
            .map((name) => ({ name }));
          res.statusCode = 200;
          res.setHeader("Content-Type", "application/json");
          res.end(JSON.stringify(names));
          return;
        }
        sendFile(res, file);
        return;
      }
      if (req.method === "PUT") {
        const body = await readBody(req);
        fs.mkdirSync(path.dirname(file), { recursive: true });
        fs.writeFileSync(file, body);
        res.statusCode = 204;
        res.end();
        return;
      }
      if (req.method === "DELETE") {
        if (fs.existsSync(file)) fs.unlinkSync(file);
        res.statusCode = 204;
        res.end();
        return;
      }
      next();
    });
  };
  return {
    name: "megablock-data",
    configureServer: attach,
    configurePreviewServer: attach,
  };
}

export default defineConfig({
  plugins: [react(), dataPlugin()],
  server: { port: 5174, fs: { allow: [path.resolve(root, "..")] } },
});
