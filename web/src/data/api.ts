export async function readJson<T>(path: string): Promise<T> {
  const response = await fetch(path);
  if (!response.ok) throw new Error(`${path} (${response.status})`);
  return (await response.json()) as T;
}

export async function readBytes(path: string): Promise<ArrayBuffer> {
  const response = await fetch(path);
  if (!response.ok) throw new Error(`${path} (${response.status})`);
  return response.arrayBuffer();
}

export async function readText(path: string): Promise<string> {
  const response = await fetch(path);
  if (!response.ok) throw new Error(`${path} (${response.status})`);
  return response.text();
}

export async function writeText(path: string, body: string): Promise<void> {
  const response = await fetch(path, {
    method: "PUT",
    headers: { "Content-Type": "text/plain" },
    body,
  });
  if (!response.ok) throw new Error(`Could not save ${path}.`);
}

export async function writeJson(path: string, body: unknown): Promise<void> {
  const response = await fetch(path, {
    method: "PUT",
    headers: { "Content-Type": "application/json" },
    body: JSON.stringify(body),
  });
  if (!response.ok) throw new Error(`Could not save ${path}.`);
}

export async function removeFile(path: string): Promise<void> {
  const response = await fetch(path, { method: "DELETE" });
  if (!response.ok) throw new Error(`Could not delete ${path}.`);
}

export async function listJson(directory: string): Promise<string[]> {
  const response = await fetch(`/data/${directory}/`);
  if (!response.ok) return [];
  const names = (await response.json()) as { name: string }[];
  return names.map((entry) => entry.name);
}
