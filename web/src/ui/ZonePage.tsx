import { useEffect, useRef, useState } from "react";
import { MAX_FLOORS, PARCEL_DEPTH_METERS, USE_COLOR, USE_ID, isWorkplace, useName, type UseName } from "../model/constants";
import { buildingOf, houseOf, jobsOf, lotArea, lotWidth, populationOf, type ZoneDesign } from "../model/zones";
import { useGame } from "../state/store";

const NEW_USES: UseName[] = ["Residential", "Office", "Commercial", "Industrial", "Services"];

export function ZonePage() {
  const zones = useGame((state) => state.zones);
  const selectedZoneId = useGame((state) => state.selectedZoneId);
  const zone = zones.find((item) => item.id === selectedZoneId) ?? zones[0];
  const [creating, setCreating] = useState(false);
  const [name, setName] = useState("");
  const [use, setUse] = useState<UseName>("Residential");
  const [notice, setNotice] = useState("");

  if (!zone) {
    return (
      <div className="editor-page">
        <button type="button" onClick={() => setCreating(true)}>New</button>
        {creating && <CreateZone name={name} setName={setName} use={use} setUse={setUse} notice={notice} setNotice={setNotice} close={() => setCreating(false)} />}
      </div>
    );
  }

  const design = zone.design;
  const workplace = isWorkplace(design.use);
  const building = buildingOf(design);
  const house = houseOf(design);
  const people = populationOf(design);
  const jobs = jobsOf(design);
  const width = Math.max(lotWidth(design), 1);

  const edit = (patch: Partial<ZoneDesign>) => useGame.getState().updateZone({ ...design, ...patch });

  return (
    <div className="editor-page">
      <aside className="panel zone-library">
        <h2>Custom zones</h2>
        <button type="button" onClick={() => setCreating(true)}>New</button>
        <label>
          Name
          <input value={zone.name} onChange={(event) => useGame.getState().renameZone(event.target.value)} />
        </label>
        <div className="zone-list">
          {zones.map((item) => (
            <button key={item.id} type="button" className={item.id === zone.id ? "is-selected" : ""} onClick={() => useGame.getState().selectZone(item.id)}>
              <i style={{ background: USE_COLOR[item.design.use] }} />
              {item.name}
            </button>
          ))}
        </div>
        <div className="row">
          <button type="button" onClick={() => void useGame.getState().saveEdits()}>Save</button>
          <button type="button" onClick={() => void useGame.getState().deleteZone()}>Delete</button>
        </div>
      </aside>
      <ZonePreview design={design} />
      <aside className="panel">
        <h2>{useName(design.use)}</h2>
        <label>
          Use
          <select value={design.use} onChange={(event) => edit({ use: Number(event.target.value), maxFloors: isWorkplace(Number(event.target.value)) ? Math.min(4, design.maxFloors) : design.maxFloors })}>
            {NEW_USES.map((item) => (
              <option key={item} value={USE_ID[item]}>{item}</option>
            ))}
          </select>
        </label>
        {workplace ? (
          <>
            <NumberField label="Parcel coverage" value={design.coverage} min={0} max={1} step={0.05} onChange={(coverage) => edit({ coverage })} />
            <NumberField label="m² per job" value={design.squareMetersPerJob} min={1} max={500} step={1} onChange={(squareMetersPerJob) => edit({ squareMetersPerJob })} />
            <NumberField label="Max height" value={design.maxFloors} min={1} max={4} step={1} suffix=" stories" onChange={(maxFloors) => edit({ maxFloors })} />
          </>
        ) : (
          <>
            <NumberField label="Households" value={design.households} min={1} max={40} step={1} onChange={(households) => edit({ households })} />
            <NumberField label="People per household" value={design.peoplePerHousehold} min={0.5} max={8} step={0.1} onChange={(peoplePerHousehold) => edit({ peoplePerHousehold })} />
            <NumberField label="Living space per person" value={design.livingSpacePerPersonM2} min={8} max={200} step={1} suffix=" m²" onChange={(livingSpacePerPersonM2) => edit({ livingSpacePerPersonM2 })} />
            <NumberField label="Max floors" value={design.maxFloors} min={1} max={MAX_FLOORS} step={1} onChange={(maxFloors) => edit({ maxFloors })} />
            <NumberField label="Parcel coverage" value={design.coverage} min={0} max={1} step={0.05} onChange={(coverage) => edit({ coverage })} />
          </>
        )}
        <div className="readout">
          <p>Building footprint {house.footprint.toFixed(1)} m²</p>
          <p>Gross floor {(house.footprint * (building.floors || 0)).toFixed(1)} m²</p>
          <p>Free space {house.free.toFixed(1)} m²</p>
          <p>Lot area {lotArea(design).toFixed(1)} m²</p>
          <p>{workplace ? "Job density" : "Population density"} {workplace
            ? (lotArea(design) <= 0 ? 0 : (jobs / lotArea(design)) * 1_000_000).toFixed(0)
            : (lotArea(design) <= 0 ? 0 : (people / lotArea(design)) * 1_000_000).toFixed(0)} /km²</p>
          <p className="muted">
            {building.hasBuilding
              ? `Building ${width.toFixed(1)} m × ${building.depth.toFixed(1)} m, ${building.floors} floors, ${(building.floors * 2.8).toFixed(1)} m tall.`
              : "These values leave no room for a building."}
          </p>
        </div>
      </aside>
      {creating && <CreateZone name={name} setName={setName} use={use} setUse={setUse} notice={notice} setNotice={setNotice} close={() => setCreating(false)} />}
    </div>
  );
}

function CreateZone({
  name,
  setName,
  use,
  setUse,
  notice,
  setNotice,
  close,
}: {
  name: string;
  setName: (value: string) => void;
  use: UseName;
  setUse: (value: UseName) => void;
  notice: string;
  setNotice: (value: string) => void;
  close: () => void;
}) {
  return (
    <form
      className="modal"
      onSubmit={(event) => {
        event.preventDefault();
        const trimmed = name.trim();
        if (!trimmed) {
          setNotice("Name the zone.");
          return;
        }
        if (useGame.getState().zones.some((zone) => zone.name.toLowerCase() === trimmed.toLowerCase())) {
          setNotice("A zone already has that name.");
          return;
        }
        void useGame.getState().createZone(trimmed, USE_ID[use]);
        setName("");
        setNotice("");
        close();
      }}
    >
      <h2>New zone</h2>
      <label>
        Type
        <select value={use} onChange={(event) => setUse(event.target.value as UseName)}>
          {NEW_USES.map((item) => <option key={item}>{item}</option>)}
        </select>
      </label>
      <label>
        Name
        <input value={name} onChange={(event) => setName(event.target.value)} />
      </label>
      {notice && <p>{notice}</p>}
      <div className="row">
        <button type="submit">Create</button>
        <button type="button" onClick={close}>Cancel</button>
      </div>
    </form>
  );
}

function NumberField({
  label,
  value,
  min,
  max,
  step,
  suffix = "",
  onChange,
}: {
  label: string;
  value: number;
  min: number;
  max: number;
  step: number;
  suffix?: string;
  onChange: (value: number) => void;
}) {
  return (
    <label>
      {label}
      <input type="number" value={Number(value.toFixed(2))} min={min} max={max} step={step} onChange={(event) => onChange(Number(event.target.value))} />
      {suffix}
    </label>
  );
}

function ZonePreview({ design }: { design: ZoneDesign }) {
  const canvas = useRef<HTMLCanvasElement>(null);
  useEffect(() => {
    const node = canvas.current;
    const context = node?.getContext("2d");
    if (!node || !context) return;
    const building = buildingOf(design);
    const width = Math.max(lotWidth(design), 8);
    const color = USE_COLOR[design.use] ?? USE_COLOR[1];
    context.clearRect(0, 0, node.width, node.height);
    context.fillStyle = "#1c1e24";
    context.fillRect(0, 0, node.width, node.height);
    const scale = Math.min((node.width - 48) / width, (node.height - 80) / PARCEL_DEPTH_METERS);
    const originX = (node.width - width * scale) / 2;
    const originY = 36;
    context.fillStyle = shade(color, 0.45);
    context.fillRect(originX, originY, width * scale, PARCEL_DEPTH_METERS * scale);
    if (building.hasBuilding) {
      context.fillStyle = shade(color, 0.28);
      context.fillRect(originX + building.x * scale, originY + building.y * scale, building.width * scale, building.depth * scale);
    }
    context.fillStyle = "#e8e6df";
    context.font = "14px Segoe UI";
    context.fillText(`${width.toFixed(1)} m wide`, originX, originY + PARCEL_DEPTH_METERS * scale + 22);
  }, [design]);
  return <canvas ref={canvas} className="zone-preview" width={640} height={420} />;
}

function shade(hex: string, value: number): string {
  const rgb = Number.parseInt(hex.slice(1), 16);
  const channels = [(rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255];
  const max = Math.max(...channels, 1);
  const scale = (value * 255) / max;
  return `rgb(${channels.map((channel) => Math.round(channel * scale)).join(",")})`;
}
