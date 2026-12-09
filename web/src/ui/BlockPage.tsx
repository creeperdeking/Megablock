import { useEffect, useRef, type PointerEvent } from "react";
import { paintBlock } from "../model/blocks";
import { packCell, useGame } from "../state/store";

const BRUSHES = [
  { label: "Empty", packed: packCell(0, 0, 0) },
  { label: "Road", packed: packCell(1, 0, 0) },
  { label: "Residential", packed: packCell(3, 1, 1) },
  { label: "Office", packed: packCell(3, 1, 2) },
  { label: "Commercial", packed: packCell(3, 1, 4) },
  { label: "Industrial", packed: packCell(3, 1, 5) },
  { label: "Services", packed: packCell(3, 1, 6) },
];

export function BlockPage() {
  const templates = useGame((state) => state.templates);
  const editingTemplateId = useGame((state) => state.editingTemplateId);
  const brush = useGame((state) => state.brush);
  const template = templates.find((item) => item.id === editingTemplateId) ?? templates[0];
  const canvas = useRef<HTMLCanvasElement>(null);
  const painting = useRef(false);

  useEffect(() => {
    const node = canvas.current;
    if (!node || !template) return;
    const context = node.getContext("2d");
    if (!context) return;
    paintBlock(context, template.width, template.height, template.cells, template.zones, template.roads);
  }, [template]);

  if (!template) return <p className="muted">No blocks yet.</p>;

  const paint = (event: PointerEvent<HTMLCanvasElement>) => {
    const node = canvas.current;
    if (!node) return;
    const rect = node.getBoundingClientRect();
    const x = Math.floor(((event.clientX - rect.left) / rect.width) * template.width);
    const y = Math.floor(((event.clientY - rect.top) / rect.height) * template.height);
    useGame.getState().paintCell(x, y);
  };

  return (
    <div className="editor-page">
      <aside className="panel">
        <h2>{template.name}</h2>
        <p className="muted">{template.width} × {template.height} cells. Painting follows the block's mirror.</p>
        <div className="brush-list">
          {BRUSHES.map((item) => (
            <button key={item.label} type="button" aria-pressed={brush === item.packed} onClick={() => useGame.getState().setBrush(item.packed)}>
              {item.label}
            </button>
          ))}
        </div>
        <p>{Math.round(template.stats.populationCapacity).toLocaleString("en-US")} inhabitants</p>
        <p>{Math.round(template.stats.jobs).toLocaleString("en-US")} jobs</p>
      </aside>
      <canvas
        ref={canvas}
        className="block-canvas"
        width={template.width}
        height={template.height}
        onPointerDown={(event) => {
          painting.current = true;
          event.currentTarget.setPointerCapture(event.pointerId);
          paint(event);
        }}
        onPointerMove={(event) => {
          if (painting.current) paint(event);
        }}
        onPointerUp={() => {
          if (!painting.current) return;
          painting.current = false;
          useGame.getState().commitTemplate();
        }}
      />
    </div>
  );
}
