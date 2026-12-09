import { useEffect } from "react";
import { formatCount } from "./model/constants";
import { cityTotals, useGame, type Tab } from "./state/store";
import { BlockPage } from "./ui/BlockPage";
import { MapPage } from "./ui/MapPage";
import { RoadPage } from "./ui/RoadPage";
import { ZonePage } from "./ui/ZonePage";

const TABS: [Tab, string][] = [
  ["map", "Map"],
  ["block", "Block editor"],
  ["road", "Road editor"],
  ["zone", "Zone editor"],
];

export function App() {
  const ready = useGame((state) => state.ready);
  const error = useGame((state) => state.error);
  const tab = useGame((state) => state.tab);
  const year = useGame((state) => state.year);
  const placements = useGame((state) => state.placements);
  const templates = useGame((state) => state.templates);
  const status = useGame((state) => state.status);

  useEffect(() => {
    void useGame.getState().load();
  }, []);

  if (error) return <p className="boot-error">{error}</p>;
  if (!ready) return <p className="boot-error">Loading Los Angeles…</p>;

  const totals = cityTotals({ placements, templates });

  return (
    <div className="app">
      <header>
        <nav>
          {TABS.map(([id, label]) => (
            <button key={id} type="button" aria-pressed={tab === id} onClick={() => useGame.getState().setTab(id)}>
              {label}
            </button>
          ))}
        </nav>
        {tab === "map" && (
          <div className="mast">
            <h1>Los Angeles, California</h1>
            <p>pop: {formatCount(totals.people)}</p>
            <strong>{year}</strong>
            <button type="button" onClick={() => useGame.getState().advanceYear()}>Next turn</button>
          </div>
        )}
        <button type="button" className="save" onClick={() => void useGame.getState().saveEdits()}>Save</button>
        {status && <span className="status">{status}</span>}
      </header>
      <main>
        {tab === "map" && <MapPage />}
        {tab === "block" && <BlockPage />}
        {tab === "road" && <RoadPage />}
        {tab === "zone" && <ZonePage />}
      </main>
    </div>
  );
}
