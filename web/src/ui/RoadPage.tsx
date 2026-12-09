import { useEffect, useRef } from "react";
import { LANE_KINDS, SPEEDS } from "../model/constants";
import { useGame, type RoadDesign, type RoadLane } from "../state/store";

const LANE_COLOR = ["#8d97a8", "#6d8a62", "#3f8f4a", "#222", "#d9d4c8", "#ece7dc", "#3c8f6a", "#c4553a", "#e0a23a", "#5c6778", "#9aa3b2", "#8a6a45", "#9a907f", "#4d7a46"];

export function RoadPage() {
  const roads = useGame((state) => state.roads);
  const selectedRoadId = useGame((state) => state.selectedRoadId);
  const road = roads.find((item) => item.id === selectedRoadId) ?? roads[0];

  if (!road) {
    return (
      <div className="editor-page">
        <button type="button" onClick={() => void useGame.getState().createRoad()}>New road</button>
      </div>
    );
  }

  const replace = (next: RoadDesign) => useGame.getState().updateRoad(next);
  const changeLane = (index: number, patch: Partial<RoadLane>) => {
    const lanes = road.lanes.map((lane, laneIndex) => (laneIndex === index ? { ...lane, ...patch } : lane));
    replace({ ...road, lanes });
  };

  return (
    <div className="editor-page">
      <aside className="panel">
        <h2>Roads</h2>
        <button type="button" onClick={() => void useGame.getState().createRoad()}>New</button>
        <div className="zone-list">
          {roads.map((item) => (
            <button key={item.id} type="button" className={item.id === road.id ? "is-selected" : ""} onClick={() => useGame.getState().selectRoad(item.id)}>
              {item.name}
            </button>
          ))}
        </div>
        <button type="button" onClick={() => void useGame.getState().deleteRoad()}>Delete</button>
      </aside>
      <RoadSection road={road} />
      <aside className="panel road-form">
        <label>
          Name
          <input value={road.name} onChange={(event) => replace({ ...road, name: event.target.value })} />
        </label>
        <label>
          Speed
          <select value={road.speed} onChange={(event) => replace({ ...road, speed: Number(event.target.value) })}>
            {SPEEDS.map((speed, index) => (
              <option key={speed.label} value={index}>{speed.label}</option>
            ))}
          </select>
        </label>
        <label>
          Divider lane
          <input type="number" min={0} max={road.lanes.length} value={road.divider} onChange={(event) => replace({ ...road, divider: Number(event.target.value) })} />
        </label>
        {road.lanes.map((lane, index) => (
          <div key={index} className="lane-row">
            <select value={lane.kind} onChange={(event) => changeLane(index, { kind: Number(event.target.value) })}>
              {LANE_KINDS.map((kind, kindIndex) => (
                <option key={kind} value={kindIndex}>{kind}</option>
              ))}
            </select>
            <input type="number" min={0} step={0.25} value={lane.paved} onChange={(event) => changeLane(index, { paved: Number(event.target.value) })} />
            <span>m</span>
            <button type="button" onClick={() => replace({ ...road, lanes: road.lanes.filter((_, laneIndex) => laneIndex !== index), divider: Math.min(road.divider, road.lanes.length - 2) })}>Remove</button>
          </div>
        ))}
        <button type="button" onClick={() => replace({ ...road, lanes: [...road.lanes, { kind: 0, paved: SPEEDS[road.speed]?.width ?? 3, grass: 0 }] })}>Add lane</button>
      </aside>
    </div>
  );
}

function RoadSection({ road }: { road: RoadDesign }) {
  const canvas = useRef<HTMLCanvasElement>(null);
  useEffect(() => {
    const node = canvas.current;
    const context = node?.getContext("2d");
    if (!node || !context) return;
    context.clearRect(0, 0, node.width, node.height);
    context.fillStyle = "#1c1e24";
    context.fillRect(0, 0, node.width, node.height);
    const total = road.lanes.reduce((sum, lane) => sum + lane.paved + lane.grass, 0) || 1;
    const scale = (node.width - 48) / total;
    let x = 24;
    road.lanes.forEach((lane, index) => {
      const width = (lane.paved + lane.grass) * scale;
      context.fillStyle = LANE_COLOR[lane.kind] ?? "#888";
      context.fillRect(x, 80, width, 160);
      if (index === road.divider) {
        context.strokeStyle = "#edd07a";
        context.strokeRect(x, 76, 2, 168);
      }
      x += width;
    });
    context.fillStyle = "#e8e6df";
    context.font = "16px Segoe UI";
    context.fillText(road.name, 24, 40);
    context.fillText(`${total.toFixed(1)} m`, 24, 280);
  }, [road]);
  return <canvas ref={canvas} className="zone-preview" width={720} height={320} />;
}
