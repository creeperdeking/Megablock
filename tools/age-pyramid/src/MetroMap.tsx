import { useEffect, useRef, useState } from "react";
import type { MouseEvent as ReactMouseEvent, PointerEvent as ReactPointerEvent } from "react";
import grid from "./metroGrid.json" with { type: "json" };
import highways from "./highways.json" with { type: "json" };
import railways from "./railways.json" with { type: "json" };
import rivers from "./rivers.json" with { type: "json" };

const COLUMNS = grid.columns;
const ROWS = grid.rows;
const METERS = grid.meters;
const ELEVATION = decode(grid.elevations);
const MIN_ZOOM = 1;
const MAX_ZOOM = 24;
const LAYER_KEY = "megablock-metro-layers";

const LAYER_CHOICES = [
  { id: "terrain", label: "Terrain", color: "#6e8f4e" },
  { id: "highways", label: "Highways", color: "#c4322e" },
  { id: "rivers", label: "Rivers", color: "#1d6f8f" },
  { id: "passenger", label: "Metro rail", color: "#2f6fed" },
  { id: "freight", label: "Freight rail", color: "#c9842a" },
] as const;

type LayerId = (typeof LAYER_CHOICES)[number]["id"];
type Layers = Record<LayerId, boolean>;

const STOPS: ReadonlyArray<readonly [number, number, number, number]> = [
  [1, 198, 176, 118],
  [80, 126, 142, 74],
  [400, 78, 108, 62],
  [900, 142, 112, 72],
  [1700, 154, 146, 136],
  [3100, 214, 208, 198],
  [3600, 244, 240, 232],
];

type Tip = { x: number; y: number; label: string; place: string };
type Cell = { col: number; row: number };
type Camera = { zoom: number; x: number; y: number };
type Drag = { id: number; sx: number; sy: number; ox: number; oy: number; moved: boolean };

export function MetroMap() {
  const canvasRef = useRef<HTMLCanvasElement>(null);
  const roadsRef = useRef<HTMLCanvasElement>(null);
  const viewportRef = useRef<HTMLDivElement>(null);
  const camera = useRef<Camera>({ zoom: 1, x: 0, y: 0 });
  const drag = useRef<Drag | null>(null);
  const [view, setView] = useState<Camera>({ zoom: 1, x: 0, y: 0 });
  const [size, setSize] = useState({ width: 0, height: 0 });
  const [tip, setTip] = useState<Tip | null>(null);
  const [start, setStart] = useState<Cell | null>(null);
  const [end, setEnd] = useState<Cell | null>(null);
  const [cursor, setCursor] = useState<Cell | null>(null);
  const [panning, setPanning] = useState(false);
  const [turns, setTurns] = useState(0);
  const [layersOpen, setLayersOpen] = useState(false);
  const [layers, setLayers] = useState<Layers>(loadLayers);

  useEffect(() => {
    function onKey(event: KeyboardEvent) {
      if (event.key !== "Escape") return;
      event.preventDefault();
      setStart(null);
      setEnd(null);
    }
    window.addEventListener("keydown", onKey);
    return () => window.removeEventListener("keydown", onKey);
  }, []);

  useEffect(() => {
    localStorage.setItem(LAYER_KEY, JSON.stringify(layers));
  }, [layers]);

  useEffect(() => {
    const canvas = canvasRef.current;
    const context = canvas?.getContext("2d");
    if (!canvas || !context) return;
    const image = context.createImageData(COLUMNS, ROWS);
    for (let index = 0; index < ELEVATION.length; index += 1) {
      const elevation = ELEVATION[index] ?? 0;
      const sourceRow = Math.floor(index / COLUMNS);
      const sourceCol = index % COLUMNS;
      const placed = project(sourceCol + 0.5, sourceRow + 0.5, turns);
      const destCol = Math.round(placed.fx * COLUMNS - 0.5);
      const destRow = Math.round(placed.fy * ROWS - 0.5);
      if (destCol < 0 || destRow < 0 || destCol >= COLUMNS || destRow >= ROWS) continue;
      const pixel = (destRow * COLUMNS + destCol) * 4;
      const [red, green, blue] = elevation <= 0 ? seaColor(-elevation) : landColor(elevation);
      image.data[pixel] = red;
      image.data[pixel + 1] = green;
      image.data[pixel + 2] = blue;
      image.data[pixel + 3] = 255;
    }
    context.putImageData(image, 0, 0);
  }, [turns]);

  useEffect(() => {
    const viewport = viewportRef.current;
    if (!viewport) return;
    const observer = new ResizeObserver(() => {
      const rect = viewport.getBoundingClientRect();
      setSize({ width: rect.width, height: rect.height });
      const fitted = clampCamera(camera.current, rect.width, rect.height);
      camera.current = fitted;
      setView(fitted);
    });
    observer.observe(viewport);
    return () => observer.disconnect();
  }, []);

  useEffect(() => {
    const viewport = viewportRef.current;
    if (!viewport) return;
    function onWheel(event: WheelEvent) {
      event.preventDefault();
      const rect = viewport?.getBoundingClientRect();
      if (!rect) return;
      const current = camera.current;
      const nextZoom = clamp(current.zoom * (event.deltaY < 0 ? 1.12 : 1 / 1.12), MIN_ZOOM, MAX_ZOOM);
      const localX = event.clientX - rect.left;
      const localY = event.clientY - rect.top;
      const worldX = (localX - current.x) / current.zoom;
      const worldY = (localY - current.y) / current.zoom;
      const next = clampCamera(
        { zoom: nextZoom, x: localX - worldX * nextZoom, y: localY - worldY * nextZoom },
        rect.width,
        rect.height,
      );
      camera.current = next;
      setView(next);
    }
    viewport.addEventListener("wheel", onWheel, { passive: false });
    return () => viewport.removeEventListener("wheel", onWheel);
  }, []);

  function zoomBy(factor: number) {
    const viewport = viewportRef.current;
    if (!viewport) return;
    const rect = viewport.getBoundingClientRect();
    const current = camera.current;
    const nextZoom = clamp(current.zoom * factor, MIN_ZOOM, MAX_ZOOM);
    const centerX = rect.width / 2;
    const centerY = rect.height / 2;
    const worldX = (centerX - current.x) / current.zoom;
    const worldY = (centerY - current.y) / current.zoom;
    const next = clampCamera(
      { zoom: nextZoom, x: centerX - worldX * nextZoom, y: centerY - worldY * nextZoom },
      rect.width,
      rect.height,
    );
    camera.current = next;
    setView(next);
  }

  function rotateMap() {
    const viewport = viewportRef.current;
    if (!viewport) return;
    const rect = viewport.getBoundingClientRect();
    const current = camera.current;
    const nextTurns = (turns + 1) % 4;
    const fx = (rect.width / 2 - current.x) / current.zoom / rect.width;
    const fy = (rect.height / 2 - current.y) / current.zoom / rect.height;
    const held = unproject(fx, fy, turns);
    const placed = project(held.col, held.row, nextTurns);
    const next = clampCamera(
      {
        zoom: current.zoom,
        x: rect.width / 2 - placed.fx * rect.width * current.zoom,
        y: rect.height / 2 - placed.fy * rect.height * current.zoom,
      },
      rect.width,
      rect.height,
    );
    camera.current = next;
    setView(next);
    setTurns(nextTurns);
  }

  function hover(event: ReactPointerEvent<HTMLDivElement>) {
    if (onChrome(event) && drag.current?.id !== event.pointerId) {
      setTip(null);
      setCursor(null);
      return;
    }
    const cell = cellAt(event.clientX, event.clientY);
    setCursor(cell);
    const active = drag.current;
    if (active?.id === event.pointerId) {
      const dx = event.clientX - active.sx;
      const dy = event.clientY - active.sy;
      if (dx * dx + dy * dy > 16) active.moved = true;
      if (active.moved) {
        const rect = viewportRef.current?.getBoundingClientRect();
        if (!rect) return;
        const next = clampCamera(
          { zoom: camera.current.zoom, x: active.ox + dx, y: active.oy + dy },
          rect.width,
          rect.height,
        );
        camera.current = next;
        setView(next);
        setPanning(true);
        setTip(null);
        return;
      }
    }
    if (!cell) {
      setTip(null);
      return;
    }
    const elevation = ELEVATION[Math.floor(cell.row) * COLUMNS + Math.floor(cell.col)];
    if (elevation === undefined) {
      setTip(null);
      return;
    }
    const frame = viewportRef.current?.getBoundingClientRect();
    const column = Math.floor(cell.col);
    const row = Math.floor(cell.row);
    setTip({
      x: event.clientX - (frame?.left ?? 0) + 14,
      y: event.clientY - (frame?.top ?? 0) + 16,
      label: elevation < 0 ? `${(-elevation).toLocaleString("en-US")} m deep` : elevation === 0 ? "Sea" : `${elevation.toLocaleString("en-US")} m`,
      place: formatPlace(column, row),
    });
  }

  function press(event: ReactPointerEvent<HTMLDivElement>) {
    if (event.button !== 0 || onChrome(event)) return;
    try {
      event.currentTarget.setPointerCapture(event.pointerId);
    } catch {
      // The pointer can already be gone. Drag still tracks this pointer id.
    }
    drag.current = {
      id: event.pointerId,
      sx: event.clientX,
      sy: event.clientY,
      ox: camera.current.x,
      oy: camera.current.y,
      moved: false,
    };
  }

  function release(event: ReactPointerEvent<HTMLDivElement>) {
    const active = drag.current;
    if (!active || active.id !== event.pointerId) return;
    drag.current = null;
    setPanning(false);
    if (active.moved || event.detail >= 2) return;
    const cell = cellAt(event.clientX, event.clientY);
    if (!cell) return;
    if (!start || end) {
      setStart(cell);
      setEnd(null);
    } else {
      setEnd(cell);
    }
  }

  function openInGoogleMaps(event: ReactMouseEvent<HTMLDivElement>) {
    if (onChrome(event) || (event.target as HTMLElement).closest("button")) return;
    const cell = cellAt(event.clientX, event.clientY);
    if (!cell) return;
    event.preventDefault();
    setStart(null);
    setEnd(null);
    const { latitude, longitude } = pixelCenter(Math.floor(cell.col), Math.floor(cell.row));
    const url = `https://www.google.com/maps/@${latitude.toFixed(5)},${longitude.toFixed(5)},16z`;
    window.open(url, "_blank", "noopener,noreferrer");
  }

  function cellAt(clientX: number, clientY: number): Cell | null {
    const rect = viewportRef.current?.getBoundingClientRect();
    if (!rect || rect.width === 0 || rect.height === 0) return null;
    const current = camera.current;
    const fx = (clientX - rect.left - current.x) / current.zoom / rect.width;
    const fy = (clientY - rect.top - current.y) / current.zoom / rect.height;
    const { col, row } = unproject(fx, fy, turns);
    if (col < 0 || row < 0 || col >= COLUMNS || row >= ROWS) return null;
    return { col, row };
  }

  const world = { transform: `translate(${view.x}px, ${view.y}px) scale(${view.zoom})` };

  useEffect(() => {
    const canvas = roadsRef.current;
    const context = canvas?.getContext("2d");
    if (!canvas || !context || size.width === 0 || size.height === 0) return;
    const ratio = window.devicePixelRatio || 1;
    const width = Math.round(size.width * ratio);
    const height = Math.round(size.height * ratio);
    if (canvas.width !== width || canvas.height !== height) {
      canvas.width = width;
      canvas.height = height;
    }
    context.setTransform(ratio, 0, 0, ratio, 0, 0);
    context.clearRect(0, 0, size.width, size.height);
    context.lineCap = "round";
    context.lineJoin = "round";
    if (layers.rivers) {
      context.lineWidth = 1.15;
      context.strokeStyle = "#3c8cae";
      context.beginPath();
      for (const line of rivers.streams) traceLine(context, line, view, size, turns);
      context.stroke();
      context.lineWidth = 2.4;
      context.strokeStyle = "#1d6f8f";
      context.beginPath();
      for (const line of rivers.rivers) traceLine(context, line, view, size, turns);
      context.stroke();
    }
    if (layers.highways) {
      context.lineWidth = 1.35;
      context.strokeStyle = "rgba(28, 25, 22, 0.72)";
      context.beginPath();
      for (const line of highways.secondary) traceLine(context, line, view, size, turns);
      context.stroke();
      context.lineWidth = 3.4;
      context.strokeStyle = "#c4322e";
      context.beginPath();
      for (const line of highways.primary) {
        traceLine(context, line, view, size, turns);
      }
      context.stroke();
    }
    if (layers.freight) {
      context.lineWidth = 2.2;
      context.strokeStyle = "#c9842a";
      context.beginPath();
      for (const line of railways.freight) traceLine(context, line, view, size, turns);
      context.stroke();
    }
    if (layers.passenger) {
      context.lineWidth = 2.8;
      context.strokeStyle = "#2f6fed";
      context.beginPath();
      for (const line of railways.passenger) traceLine(context, line, view, size, turns);
      context.stroke();
    }
    if (!layers.highways) return;
    context.fillStyle = "#f7f3ea";
    context.strokeStyle = "#1c1916";
    context.lineWidth = 1;
    for (const dot of highways.dots) {
      const col = dot[0];
      const row = dot[1];
      if (col === undefined || row === undefined) continue;
      const point = toScreen({ col, row }, view, size, turns);
      context.beginPath();
      context.arc(point.x, point.y, 2.6, 0, Math.PI * 2);
      context.fill();
      context.stroke();
    }
  }, [view, size, turns, layers]);

  const far = end ?? (start ? cursor : null);
  const distance = start && far ? metersBetween(start, far) : null;
  const startScreen = start ? toScreen(start, view, size, turns) : null;
  const farScreen = far ? toScreen(far, view, size, turns) : null;
  const northEdge = toScreen(northPoint(), view, size, turns);
  const mapCenter = toScreen({ col: COLUMNS / 2, row: ROWS / 2 }, view, size, turns);
  const towardX = mapCenter.x - northEdge.x;
  const towardY = mapCenter.y - northEdge.y;
  const toward = Math.hypot(towardX, towardY) || 1;
  const northMark = {
    x: northEdge.x + (towardX / toward) * 18,
    y: northEdge.y + (towardY / toward) * 18,
  };

  return (
    <section className="sheet metro" aria-label="Elevation from Ventura to Redlands">
      <div className="metro-fit">
      <div
        ref={viewportRef}
        className={panning ? "metro-viewport is-panning" : "metro-viewport"}
        style={{
          aspectRatio: `${COLUMNS} / ${ROWS}`,
          width: `min(100cqi, calc(100cqh * ${COLUMNS} / ${ROWS}))`,
        }}
        onPointerDown={press}
        onPointerMove={hover}
        onPointerUp={release}
        onDoubleClick={openInGoogleMaps}
        onPointerLeave={() => {
          setTip(null);
          setCursor(null);
        }}
      >
        <canvas
          ref={canvasRef}
          className="metro-canvas"
          width={COLUMNS}
          height={ROWS}
          style={{ ...world, visibility: layers.terrain ? "visible" : "hidden" }}
        />
        <canvas ref={roadsRef} className="metro-roads" />
        {startScreen && farScreen && distance !== null && (
          <svg className="metro-overlay" aria-hidden="true">
            <line className="metro-line-halo" x1={startScreen.x} y1={startScreen.y} x2={farScreen.x} y2={farScreen.y} />
            <line className="metro-line" x1={startScreen.x} y1={startScreen.y} x2={farScreen.x} y2={farScreen.y} />
            <circle className="metro-pin" cx={startScreen.x} cy={startScreen.y} r="5" />
            {end && <circle className="metro-pin" cx={farScreen.x} cy={farScreen.y} r="5" />}
          </svg>
        )}
        {startScreen && !farScreen && <svg className="metro-overlay" aria-hidden="true"><circle className="metro-pin" cx={startScreen.x} cy={startScreen.y} r="5" /></svg>}
        {distance !== null && startScreen && farScreen && (
          <p
            className="metro-tip metro-distance"
            style={{
              left: clamp(startScreen.x + (farScreen.x - startScreen.x) / 2, 48, Math.max(48, size.width - 48)),
              top: clamp(startScreen.y + (farScreen.y - startScreen.y) / 2, 28, Math.max(28, size.height - 12)),
            }}
          >
            {formatDistance(distance)}
          </p>
        )}
        {tip && (
          <p className="metro-tip" style={{ left: tip.x, top: tip.y }}>
            {tip.label}
            <span className="metro-tip-place">{tip.place}</span>
          </p>
        )}
        {size.width > 0 && (
          <span className="metro-north" style={{ left: northMark.x, top: northMark.y }} aria-hidden="true">
            N
          </span>
        )}
        <div className="metro-layers">
          <button
            type="button"
            aria-expanded={layersOpen}
            aria-controls="metro-layer-menu"
            onClick={() => setLayersOpen((open) => !open)}
          >
            Layers
          </button>
          {layersOpen && (
            <div id="metro-layer-menu" className="metro-layer-menu" role="group" aria-label="Map layers">
              {LAYER_CHOICES.map((layer) => (
                <label key={layer.id}>
                  <input
                    type="checkbox"
                    checked={layers[layer.id]}
                    onChange={() => setLayers((current) => ({ ...current, [layer.id]: !current[layer.id] }))}
                  />
                  <span className={layer.id === "terrain" ? "metro-swatch is-fill" : "metro-swatch"} style={{ background: layer.color }} />
                  {layer.label}
                </label>
              ))}
            </div>
          )}
        </div>
        <div className="metro-zoom">
          <div className="metro-rotate">
            <span className="metro-angle">{grid.rotation + turns * 90}°</span>
            <button type="button" aria-label={`Rotate map clockwise, currently ${grid.rotation + turns * 90} degrees`} onClick={rotateMap}>
              ↻
            </button>
          </div>
          <button type="button" aria-label="Zoom in" onClick={() => zoomBy(1.4)}>
            +
          </button>
          <button type="button" aria-label="Zoom out" onClick={() => zoomBy(1 / 1.4)}>
            −
          </button>
        </div>
      </div>
      </div>
      <p className="caption">
        One pixel per 768 meters, sampled on a grid turned −49°. The ↻ button turns the map another 90° clockwise, and N marks north. Layers shows and hides the terrain, highways, rivers, and rail, and the page keeps that choice. Limited-access
        highways are the thicker red lines. Rivers are the thicker teal lines, and streams are the thinner ones. Metro and commuter rail are blue, and freight-only rail is gold. Dots mark
        where two highways meet. Scroll to zoom and drag to move. Click
        two places to measure the distance between them. Press Escape to clear it. Double-click a pixel to open it in
        Google Maps. Hover
        still reads elevation, sea depth, and position.
      </p>
    </section>
  );
}

function onChrome(event: { target: EventTarget | null }) {
  return Boolean((event.target as HTMLElement | null)?.closest(".metro-zoom, .metro-layers"));
}

function loadLayers(): Layers {
  const layers: Layers = { terrain: true, highways: true, rivers: true, passenger: true, freight: true };
  try {
    const raw = localStorage.getItem(LAYER_KEY);
    if (!raw) return layers;
    const parsed: unknown = JSON.parse(raw);
    if (!parsed || typeof parsed !== "object") return layers;
    const record = parsed as Record<string, unknown>;
    for (const layer of LAYER_CHOICES) {
      const stored = record[layer.id];
      if (typeof stored === "boolean") layers[layer.id] = stored;
    }
  } catch {
    return layers;
  }
  return layers;
}

function northPoint() {
  const phi = (-grid.rotation * Math.PI) / 180;
  const stepX = Math.sin(phi);
  const stepY = Math.cos(phi);
  const reach = (COLUMNS / 2 - 4) / Math.max(Math.abs(stepX), Math.abs(stepY), 0.001);
  return { col: COLUMNS / 2 + stepX * reach, row: ROWS / 2 + stepY * reach };
}

function traceLine(
  context: CanvasRenderingContext2D,
  line: readonly number[],
  cameraState: Camera,
  size: { width: number; height: number },
  turns: number,
) {
  const firstCol = line[0];
  const firstRow = line[1];
  if (firstCol === undefined || firstRow === undefined) return;
  const start = toScreen({ col: firstCol, row: firstRow }, cameraState, size, turns);
  context.moveTo(start.x, start.y);
  for (let index = 2; index < line.length; index += 2) {
    const col = line[index];
    const row = line[index + 1];
    if (col === undefined || row === undefined) continue;
    const point = toScreen({ col, row }, cameraState, size, turns);
    context.lineTo(point.x, point.y);
  }
}

function formatPlace(column: number, row: number) {
  const { latitude, longitude } = pixelCenter(column, row);
  const north = latitude >= 0 ? "N" : "S";
  const east = longitude >= 0 ? "E" : "W";
  return `${Math.abs(latitude).toFixed(5)}° ${north}, ${Math.abs(longitude).toFixed(5)}° ${east}`;
}

function pixelCenter(column: number, row: number) {
  const cx = column + 0.5 - COLUMNS / 2;
  const ry = row + 0.5 - ROWS / 2;
  const east = cx * grid.colEast + ry * grid.rowEast;
  const north = cx * grid.colNorth + ry * grid.rowNorth;
  return {
    latitude: grid.centerLat + north / grid.latScale,
    longitude: grid.centerLon + east / grid.lonScale,
  };
}

function toScreen(cell: Cell, cameraState: Camera, size: { width: number; height: number }, turns: number) {
  const { fx, fy } = project(cell.col, cell.row, turns);
  return {
    x: cameraState.x + fx * size.width * cameraState.zoom,
    y: cameraState.y + fy * size.height * cameraState.zoom,
  };
}

function project(col: number, row: number, turns: number) {
  let x = col / COLUMNS - 0.5;
  let y = row / ROWS - 0.5;
  for (let turn = 0; turn < turns; turn += 1) {
    const nextX = -y;
    const nextY = x;
    x = nextX;
    y = nextY;
  }
  return { fx: x + 0.5, fy: y + 0.5 };
}

function unproject(fx: number, fy: number, turns: number) {
  let x = fx - 0.5;
  let y = fy - 0.5;
  for (let turn = 0; turn < turns; turn += 1) {
    const nextX = y;
    const nextY = -x;
    x = nextX;
    y = nextY;
  }
  return { col: (x + 0.5) * COLUMNS, row: (y + 0.5) * ROWS };
}

function metersBetween(from: Cell, to: Cell) {
  const east = (to.col - from.col) * METERS;
  const north = (from.row - to.row) * METERS;
  return Math.hypot(east, north);
}

function formatDistance(meters: number) {
  if (meters < 1000) return `${Math.round(meters).toLocaleString("en-US")} m`;
  const kilometers = meters / 1000;
  const digits = kilometers < 10 ? 2 : kilometers < 100 ? 1 : 0;
  return `${kilometers.toLocaleString("en-US", { maximumFractionDigits: digits, minimumFractionDigits: digits })} km`;
}

function clampCamera(next: Camera, width: number, height: number): Camera {
  const zoom = clamp(next.zoom, MIN_ZOOM, MAX_ZOOM);
  return {
    zoom,
    x: clamp(next.x, width - width * zoom, 0),
    y: clamp(next.y, height - height * zoom, 0),
  };
}

function clamp(value: number, min: number, max: number) {
  return Math.min(max, Math.max(min, value));
}

const SEA_STOPS: ReadonlyArray<readonly [number, number, number, number]> = [
  [0, 118, 186, 188],
  [40, 52, 140, 162],
  [150, 28, 96, 128],
  [500, 14, 54, 88],
  [1200, 6, 28, 52],
];

function seaColor(depth: number): [number, number, number] {
  return shade(SEA_STOPS, depth);
}

function landColor(meters: number): [number, number, number] {
  return shade(STOPS, meters);
}

function shade(
  stops: ReadonlyArray<readonly [number, number, number, number]>,
  meters: number,
): [number, number, number] {
  const first = stops[0];
  const last = stops[stops.length - 1];
  if (!first || !last || meters <= first[0]) return [first?.[1] ?? 0, first?.[2] ?? 0, first?.[3] ?? 0];
  if (meters >= last[0]) return [last[1], last[2], last[3]];
  for (let index = 1; index < stops.length; index += 1) {
    const right = stops[index];
    const left = stops[index - 1];
    if (!right || !left || meters > right[0]) continue;
    const span = right[0] - left[0];
    const mix = span === 0 ? 0 : (meters - left[0]) / span;
    return [
      Math.round(left[1] + (right[1] - left[1]) * mix),
      Math.round(left[2] + (right[2] - left[2]) * mix),
      Math.round(left[3] + (right[3] - left[3]) * mix),
    ];
  }
  return [last[1], last[2], last[3]];
}

function decode(encoded: string): Int16Array {
  const binary = atob(encoded);
  const bytes = new Uint8Array(binary.length);
  for (let index = 0; index < binary.length; index += 1) bytes[index] = binary.charCodeAt(index);
  return new Int16Array(bytes.buffer);
}
