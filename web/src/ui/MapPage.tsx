import { useEffect, useRef } from "react";
import { paintBlock } from "../model/blocks";
import { type InfraKind } from "../model/constants";
import { type Template } from "../state/store";
import { useGame } from "../state/store";
import { createMap } from "../view/createMap";
import { CensusPanel } from "./CensusPanel";

const LAYERS = [
  ["altitude", "Altitude"],
  ["rivers", "Rivers"],
  ["contours", "Contours"],
  ["elevations", "Elevations"],
  ["blocks", "Blocks"],
  ["infrastructure", "Infrastructure"],
] as const;

export function MapPage() {
  const host = useRef<HTMLDivElement>(null);
  const ready = useGame((state) => state.ready);
  const tool = useGame((state) => state.tool);
  const infraKind = useGame((state) => state.infraKind);
  const waterOpen = useGame((state) => state.waterOpen);
  const powerOpen = useGame((state) => state.powerOpen);
  const layers = useGame((state) => state.layers);
  const templates = useGame((state) => state.templates);
  const selectedTemplateId = useGame((state) => state.selectedTemplateId);
  const measureNote = useGame((state) => state.measureNote);
  const status = useGame((state) => state.status);

  useEffect(() => {
    const node = host.current;
    if (!node || !ready) return;
    let handle: Awaited<ReturnType<typeof createMap>> | null = null;
    let cancel = false;
    void createMap(node).then((created) => {
      if (cancel) {
        created.destroy();
        return;
      }
      handle = created;
      created.sync(useGame.getState());
      const unsubscribe = useGame.subscribe((state) => created.sync(state));
      handle = { sync: created.sync, destroy: () => { unsubscribe(); created.destroy(); } };
    });
    return () => {
      cancel = true;
      handle?.destroy();
    };
  }, [ready]);

  return (
    <div className="map-page">
      <CensusPanel />
      <div className="map-frame">
        <div className="map-host" ref={host} />
        <div className="layers">
          <strong>Layers</strong>
          {LAYERS.map(([key, label]) => (
            <label key={key}>
              <input type="checkbox" checked={layers[key]} onChange={() => useGame.getState().toggleLayer(key)} />
              {label}
            </label>
          ))}
        </div>
        <div className="tools">
          <ToolButton
            caption="Select"
            glyph="select"
            pressed={tool === "select"}
            title="Drag to pan the map."
            onClick={() => useGame.getState().setTool("select")}
          />
          <ToolButton
            caption="Railway"
            glyph="railway"
            pressed={tool === "infrastructure" && infraKind === "Railway"}
            title="Trace a railway. Click a point on the half-block grid."
            onClick={() => useGame.getState().setInfraKind("Railway")}
          />
          <ToolButton
            caption="Highway"
            glyph="highway"
            pressed={tool === "infrastructure" && infraKind === "Highway"}
            title="Trace a highway. Click a point on the half-block grid."
            onClick={() => useGame.getState().setInfraKind("Highway")}
          />
          <div className="tool-slot">
            {waterOpen && (
              <KindMenu
                choices={[
                  ["Aqueduct", "aqueduct", "Trace an aqueduct. It can start and end on a dam."],
                  ["Dam", "dam", "Click two points on the half-block grid."],
                ]}
                active={tool === "infrastructure" ? infraKind : null}
              />
            )}
            <ToolButton
              caption="Water"
              glyph="water"
              pressed={waterOpen || (tool === "infrastructure" && (infraKind === "Aqueduct" || infraKind === "Dam"))}
              title="Choose an aqueduct or a dam."
              onClick={() => {
                const state = useGame.getState();
                const tracing = state.tool === "infrastructure" && (state.infraKind === "Aqueduct" || state.infraKind === "Dam");
                state.setWaterOpen(tracing || !state.waterOpen);
              }}
            />
          </div>
          <div className="tool-slot">
            {powerOpen && (
              <KindMenu
                choices={[
                  ["Power line", "power", "Trace a power line on the half-block grid."],
                  ["Hydro plant", "hydro", "Place a plant on a block a river runs through, then trace a conduit."],
                ]}
                active={tool === "infrastructure" ? infraKind : null}
              />
            )}
            <ToolButton
              caption="Power"
              glyph="power"
              pressed={powerOpen || (tool === "infrastructure" && (infraKind === "PowerGrid" || infraKind === "Conduit"))}
              title="Choose a power line or a hydro plant."
              onClick={() => {
                const state = useGame.getState();
                const tracing = state.tool === "infrastructure" && (state.infraKind === "PowerGrid" || state.infraKind === "Conduit");
                state.setPowerOpen(tracing || !state.powerOpen);
              }}
            />
          </div>
          <ToolButton
            caption="Delete"
            glyph="delete"
            pressed={tool === "erase"}
            title="Click a block to remove it."
            onClick={() => useGame.getState().setTool("erase")}
          />
          <ToolButton
            caption="Measure"
            glyph="measure"
            pressed={tool === "measure"}
            title="Click two points. The line shows its length."
            onClick={() => useGame.getState().setTool("measure")}
          />
        </div>
        {(measureNote || status) && <p className="map-note">{measureNote || status}</p>}
      </div>
      <aside className="palette">
        <h2>Blocks</h2>
        <p className="muted">Choose a block, then click the map to place it. Delete removes the block under the cursor.</p>
        {templates.map((template) => (
          <button
            key={template.id}
            type="button"
            className={template.id === selectedTemplateId ? "block-card is-selected" : "block-card"}
            onClick={() => useGame.getState().selectTemplate(template.id)}
          >
            <BlockSwatch template={template} />
            <span>{template.name}</span>
          </button>
        ))}
      </aside>
    </div>
  );
}

function KindMenu({
  choices,
  active,
}: {
  choices: [string, Glyph, string][];
  active: InfraKind | null;
}) {
  return (
    <div className="kind-menu">
      {choices.map(([caption, glyph, title]) => {
        const kind: InfraKind = glyph === "aqueduct" ? "Aqueduct" : glyph === "dam" ? "Dam" : glyph === "power" ? "PowerGrid" : "Conduit";
        return (
          <button
            key={caption}
            type="button"
            className="kind-choice"
            title={title}
            aria-pressed={active === kind}
            tabIndex={-1}
            onClick={() => useGame.getState().setInfraKind(kind)}
          >
            <ToolGlyph name={glyph} />
            {caption}
          </button>
        );
      })}
    </div>
  );
}

type Glyph = "select" | "railway" | "highway" | "water" | "power" | "delete" | "measure" | "aqueduct" | "dam" | "hydro";

function ToolButton({
  caption,
  glyph,
  pressed,
  title,
  onClick,
}: {
  caption: string;
  glyph: Glyph;
  pressed: boolean;
  title: string;
  onClick: () => void;
}) {
  return (
    <button type="button" className="tool-button" aria-pressed={pressed} title={title} tabIndex={-1} onClick={onClick}>
      <ToolGlyph name={glyph} />
      <span>{caption}</span>
    </button>
  );
}

function ToolGlyph({ name }: { name: Glyph }) {
  if (name === "select") {
    return (
      <svg viewBox="0 0 34 28" aria-hidden="true">
        <path d="M8 4 L8 16 M8 4 L20 4 M8 4 L22 22" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" />
      </svg>
    );
  }
  if (name === "railway") {
    return (
      <svg viewBox="0 0 34 28" aria-hidden="true">
        <path d="M3 10 H31 M3 18 H31" stroke="#dce0e8" strokeWidth="1.6" />
        <path d="M8 7 V21 M14 7 V21 M20 7 V21 M26 7 V21" stroke="#9e8057" strokeWidth="2.4" />
      </svg>
    );
  }
  if (name === "highway") {
    return (
      <svg viewBox="0 0 34 28" aria-hidden="true">
        <path d="M3 14 H31" stroke="#e68c2e" strokeWidth="7" strokeLinecap="round" />
        <path d="M7 14 H12 M15 14 H20 M23 14 H28" stroke="#faf3e0" strokeWidth="1.4" />
      </svg>
    );
  }
  if (name === "water" || name === "aqueduct") {
    return (
      <svg viewBox="0 0 34 28" aria-hidden="true">
        <path d="M3 10 H31" stroke="#40a0c7" strokeWidth="2" strokeLinecap="round" />
        <path d="M4 18 L10 13 L16 18 L22 13 L28 18" fill="none" stroke="#40a0c7" strokeWidth="2" strokeLinecap="round" strokeLinejoin="round" />
      </svg>
    );
  }
  if (name === "power") {
    return (
      <svg viewBox="0 0 34 28" aria-hidden="true">
        <path d="M20 3 L11 14 H17 L13 25 L25 12 H18 Z" fill="#f2d638" />
      </svg>
    );
  }
  if (name === "dam") {
    return (
      <svg viewBox="0 0 34 28" aria-hidden="true">
        <path d="M3 9 H13 V22 L3 17 Z" fill="#40a0c7" />
        <path d="M12 5 H18 L24 24 H9 Z" fill="#c7a36b" />
      </svg>
    );
  }
  if (name === "hydro") {
    return (
      <svg viewBox="0 0 34 28" aria-hidden="true">
        <rect x="4" y="8" width="10" height="12" fill="#c7a36b" />
        <circle cx="22" cy="11" r="4" fill="none" stroke="#59c7f2" strokeWidth="2" />
        <path d="M22 15 V23 M16 23 H28" stroke="#59c7f2" strokeWidth="2" strokeLinecap="round" />
      </svg>
    );
  }
  if (name === "delete") {
    return (
      <svg viewBox="0 0 34 28" aria-hidden="true">
        <path d="M6 6 H13 M6 6 V13 M21 6 H28 M28 6 V13 M6 22 H13 M6 15 V22 M21 22 H28 M28 15 V22" fill="none" stroke="#db5248" strokeWidth="2" strokeLinecap="round" />
      </svg>
    );
  }
  return (
    <svg viewBox="0 0 34 28" aria-hidden="true">
      <path d="M6 22 L28 6 M6 16 V26 M28 3 V13" fill="none" stroke="currentColor" strokeWidth="2" strokeLinecap="round" />
    </svg>
  );
}

export function BlockSwatch({ template }: { template: Template }) {
  const canvas = useRef<HTMLCanvasElement>(null);
  useEffect(() => {
    const node = canvas.current;
    if (!node) return;
    const context = node.getContext("2d");
    if (!context) return;
    paintBlock(context, template.width, template.height, template.cells, template.zones, template.roads);
  }, [template]);
  return <canvas ref={canvas} width={template.width} height={template.height} className="swatch" />;
}
