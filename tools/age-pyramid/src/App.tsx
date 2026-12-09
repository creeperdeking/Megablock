import { useEffect, useMemo, useRef, useState } from "react";
import { Drivers } from "./Drivers.tsx";
import { MetroMap } from "./MetroMap.tsx";
import { PyramidChart } from "./PyramidChart.tsx";
import {
  COHORTS,
  bandTotal,
  density,
  formatAge,
  formatInt,
  formatPercent,
  malesPer100Females,
  medianAge,
  population,
  sexTotals,
  share,
  type CohortId,
  type Sex,
} from "./model.ts";
import { END_YEAR, START_YEAR, loadRun, project, saveRun } from "./simulate.ts";

const GROUPS = [
  { label: "Children, 0–12", ids: ["children", "kids"] },
  { label: "Adolescents, 13–22", ids: ["adolescents"] },
  { label: "Adults, 23–65", ids: ["young", "older"] },
  { label: "Seniors, 66+", ids: ["seniors", "elders"] },
] as const;

export default function App() {
  const saved = useMemo(() => loadRun(), []);
  const [scale, setScale] = useState(saved.scale);
  const [year, setYear] = useState(saved.year);
  const [playing, setPlaying] = useState(false);
  const [tab, setTab] = useState<"population" | "map">("population");
  const yearRef = useRef(year);
  const [active, setActive] = useState<CohortId | null>(null);
  const frames = useMemo(() => project(scale), [scale]);
  const frame = frames[year - START_YEAR] ?? frames[0];
  const pyramid = frame.pyramid;
  const total = population(pyramid);
  const sexes = sexTotals(pyramid);
  const ratio = malesPer100Females(pyramid);
  const increase = frame.births - frame.deaths;

  useEffect(() => {
    const id = window.setTimeout(() => saveRun({ scale, year }), 200);
    return () => window.clearTimeout(id);
  }, [scale, year]);

  useEffect(() => {
    yearRef.current = year;
  }, [year]);

  useEffect(() => {
    if (!playing) return;
    const id = window.setInterval(() => {
      if (yearRef.current >= END_YEAR) {
        setPlaying(false);
        return;
      }
      setYear(yearRef.current + 1);
    }, 80);
    return () => window.clearInterval(id);
  }, [playing]);

  function scalePopulation(target: number) {
    const current = Math.max(1, total);
    setScale((currentScale) => (currentScale * target) / current);
  }

  function togglePlay() {
    if (playing && year < END_YEAR) {
      setPlaying(false);
      return;
    }
    if (year >= END_YEAR) setYear(START_YEAR);
    setPlaying(true);
  }

  return (
    <div className={tab === "map" ? "app app-map" : "app"}>
      <nav className="tabs" aria-label="Sections">
        <button type="button" aria-pressed={tab === "population"} onClick={() => setTab("population")}>
          Population
        </button>
        <button type="button" aria-pressed={tab === "map"} onClick={() => setTab("map")}>
          Metro map
        </button>
      </nav>
      {tab === "map" ? (
        <>
          <header className="masthead">
            <div>
              <p className="eyebrow">Ventura to Redlands</p>
              <h1>Metro map</h1>
              <p className="lede">
                Each pixel is 768 meters across. Limited-access highways are red. Rivers and streams are teal.
                Metro and commuter rail are blue, and freight-only rail is gold. Scroll to zoom, drag to move, and click
                twice to measure a distance.
              </p>
            </div>
          </header>
          <MetroMap />
        </>
      ) : (
        <>
      <header className="masthead">
        <div>
          <p className="eyebrow">Population structure</p>
          <h1>Age pyramid</h1>
          <p className="lede">
            The US age structure, one year at a time, from 1860 to 2060. Each year uses that year’s
            fertility at each age of mother and that year’s chance of surviving each age. The broad
            age groups stay within 15% of the US census.
          </p>
        </div>
        <PopulationField total={total} onCommit={scalePopulation} />
      </header>

      <div className="transport">
        <button type="button" className="play" aria-pressed={playing && year < END_YEAR} onClick={togglePlay}>
          {playing && year < END_YEAR ? "Pause" : "Play"}
        </button>
        <input
          className="year-slider"
          type="range"
          min={START_YEAR}
          max={END_YEAR}
          step={1}
          value={year}
          aria-label="Year"
          aria-valuetext={String(year)}
          onChange={(event) => setYear(Number(event.target.value))}
        />
        <p className="year">{year}</p>
      </div>

      <main>
        <div className="layout">
          <section className="sheet chart-sheet" aria-label="Pyramid">
            <PyramidChart
              pyramid={pyramid}
              active={active}
              editable={false}
              onActive={setActive}
              onCount={() => undefined}
            />
            <p className="caption">
              The 1860 start is the US census age structure. Later years are the survivors of the year
              before, plus births. The 86+ band is drawn as 15 years, through age 100.
            </p>
          </section>

          <aside className="sheet editor">
            <div className="summary">
              <dl>
                <div>
                  <dt>Median age</dt>
                  <dd>{formatAge(medianAge(pyramid))}</dd>
                </div>
                <div>
                  <dt>Fertility</dt>
                  <dd>{frame.tfr.toFixed(2)}</dd>
                </div>
                <div>
                  <dt>Births</dt>
                  <dd>{formatInt(frame.births)}</dd>
                </div>
                <div>
                  <dt>Deaths</dt>
                  <dd>{formatInt(frame.deaths)}</dd>
                </div>
                <div>
                  <dt>Male life expectancy</dt>
                  <dd>{frame.maleE0.toFixed(0)}</dd>
                </div>
                <div>
                  <dt>Female life expectancy</dt>
                  <dd>{frame.femaleE0.toFixed(0)}</dd>
                </div>
                <div>
                  <dt>Males / 100 females</dt>
                  <dd>{ratio === null ? "—" : ratio.toFixed(1)}</dd>
                </div>
                <div>
                  <dt>Natural increase</dt>
                  <dd>
                    {increase >= 0 ? "+" : "−"}
                    {formatInt(Math.abs(increase))}
                  </dd>
                </div>
              </dl>
              <ul className="shares">
                {GROUPS.map((group) => (
                  <li key={group.label}>
                    <span>{group.label}</span>
                    <strong>{formatPercent(share(pyramid, group.ids))}</strong>
                  </li>
                ))}
              </ul>
              <p className="band-meta">
                {formatInt(sexes.male)} male
                <span className="dot">·</span>
                {formatInt(sexes.female)} female
              </p>
            </div>

            <ol className="bands">
              {[...COHORTS].reverse().map((cohort) => {
                const band = pyramid[cohort.id];
                const count = bandTotal(band);
                return (
                  <li
                    key={cohort.id}
                    className={active === cohort.id ? "band is-active" : "band"}
                    onMouseEnter={() => setActive(cohort.id)}
                    onMouseLeave={() => setActive(null)}
                  >
                    <div className="band-heading">
                      <h2>{cohort.label}</h2>
                      <span>
                        {cohort.range}
                        <span className="dot">·</span>
                        {cohort.years} years
                      </span>
                    </div>
                    <div className="counts">
                      <CountField
                        label="Male"
                        sex="male"
                        value={band.male}
                        disabled
                        onChange={() => undefined}
                      />
                      <CountField
                        label="Female"
                        sex="female"
                        value={band.female}
                        disabled
                        onChange={() => undefined}
                      />
                    </div>
                    <p className="band-meta">
                      {formatPercent(total === 0 ? 0 : count / total)} of the city
                      <span className="dot">·</span>
                      {formatInt(Math.round(density(count, cohort.years)))} per year of age
                    </p>
                  </li>
                );
              })}
            </ol>
          </aside>
        </div>

        <Drivers year={year} />
      </main>
        </>
      )}
    </div>
  );
}

function PopulationField({ total, onCommit }: { total: number; onCommit: (value: number) => void }) {
  const [draft, setDraft] = useState<string | null>(null);

  function commit(raw: string) {
    const text = raw.replace(/,/g, "").trim();
    if (text === "") return;
    const parsed = Number(text);
    if (Number.isFinite(parsed)) onCommit(parsed);
  }

  return (
    <label className="population">
      Population
      <input
        inputMode="numeric"
        value={draft ?? formatInt(total)}
        onFocus={(event) => {
          setDraft(String(total));
          event.currentTarget.select();
        }}
        onChange={(event) => setDraft(event.currentTarget.value)}
        onBlur={(event) => {
          commit(event.currentTarget.value);
          setDraft(null);
        }}
        onKeyDown={(event) => {
          if (event.key === "Enter") event.currentTarget.blur();
        }}
      />
    </label>
  );
}

function CountField({
  label,
  sex,
  value,
  disabled,
  onChange,
}: {
  label: string;
  sex: Sex;
  value: number;
  disabled: boolean;
  onChange: (value: number) => void;
}) {
  return (
    <label className={`count ${sex}`}>
      {label}
      <input
        type="number"
        min={0}
        step={1}
        value={value}
        disabled={disabled}
        onChange={(event) => onChange(event.target.value === "" ? 0 : Number(event.target.value))}
      />
    </label>
  );
}
