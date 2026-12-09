import { useMemo } from "react";
import { formatCount } from "../model/constants";
import { structureFor, type AgeBand } from "../model/population";
import { cityTotals, useGame } from "../state/store";

export function CensusPanel() {
  const year = useGame((state) => state.year);
  const placements = useGame((state) => state.placements);
  const templates = useGame((state) => state.templates);
  const totals = useMemo(() => cityTotals({ placements, templates }), [placements, templates]);
  const bands = structureFor(year, totals.people);

  return (
    <aside className="census">
      <div className="figures">
        <p>Jobs</p>
        <strong>{formatCount(totals.jobs)}</strong>
        <p>Inhabitants</p>
        <strong>{formatCount(totals.people)}</strong>
      </div>
      <div className="pyramid-wrap">
        {bands ? <Pyramid bands={bands} /> : <p className="muted">The age structure for this year is unavailable.</p>}
      </div>
    </aside>
  );
}

function Pyramid({ bands }: { bands: AgeBand[] }) {
  const peak = Math.max(1, ...bands.flatMap((band) => [band.male / band.years, band.female / band.years]));
  const years = bands.reduce((sum, band) => sum + band.years, 0);
  return (
    <div className="pyramid" aria-label="Age pyramid">
      <div className="pyramid-head">
        <span className="male">Male</span>
        <span>Age</span>
        <span className="female">Female</span>
      </div>
      <div className="pyramid-rows">
        {[...bands].reverse().map((band) => (
          <div key={band.range} className="pyramid-row" style={{ flexGrow: band.years / years }}>
            <div className="bar male" style={{ width: `${(band.male / band.years / peak) * 100}%` }} />
            <span>{band.range}</span>
            <div className="bar female" style={{ width: `${(band.female / band.years / peak) * 100}%` }} />
          </div>
        ))}
      </div>
      <p className="muted center">People per year of age</p>
    </div>
  );
}
