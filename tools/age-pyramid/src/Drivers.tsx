import type { ReactNode } from "react";
import { expectancyCurve, fertilityCurve, mortalityCurve } from "./simulate.ts";

const WIDTH = 460;
const HEIGHT = 250;
const LEFT = 44;
const RIGHT = 12;
const TOP = 28;
const BOTTOM = 32;

type Props = {
  year: number;
};

export function Drivers({ year }: Props) {
  const fertility = fertilityCurve(year);
  const mortality = mortalityCurve(year);
  const expectancy = expectancyCurve(year);

  return (
    <section className="sheet drivers" aria-label="Fertility, mortality, and life expectancy">
      <div className="drivers-head">
        <div>
          <h2>Fertility and mortality in {year}</h2>
          <p>These are the US schedules for this year. The pyramid uses them one age at a time.</p>
        </div>
      </div>
      <div className="curve-grid">
        <Curve
          label="Births per 1,000 women"
          max={320}
          ticks={[0, 100, 200, 300]}
          xTicks={[10, 20, 30, 40, 50]}
          xMin={10}
          xMax={50}
        >
          <polyline
            className="tfr-line"
            points={linePoints(10, 49, 320, (age) => (fertility[age - 10] ?? 0) * 1000)}
          />
        </Curve>
        <Curve
          label="Deaths per 1,000 people"
          max={400}
          ticks={[0, 100, 200, 300, 400]}
          xTicks={[0, 20, 40, 60, 80, 100]}
          xMin={0}
          xMax={100}
        >
          <polyline
            className="e0-line male"
            points={linePoints(0, 100, 400, (age) => (mortality.male[age] ?? 0) * 1000)}
          />
          <polyline
            className="e0-line female"
            points={linePoints(0, 100, 400, (age) => (mortality.female[age] ?? 0) * 1000)}
          />
          <SexKey side="left" />
        </Curve>
        <Curve
          label="Years of life remaining"
          max={90}
          ticks={[0, 30, 60, 90]}
          xTicks={[0, 20, 40, 60, 80, 100]}
          xMin={0}
          xMax={100}
          wide
        >
          <polyline
            className="e0-line male"
            points={linePoints(0, 100, 90, (age) => expectancy.male[age] ?? 0)}
          />
          <polyline
            className="e0-line female"
            points={linePoints(0, 100, 90, (age) => expectancy.female[age] ?? 0)}
          />
          <SexKey side="right" />
        </Curve>
      </div>
      <p className="caption">
        Fertility is the US rate by age of mother: the Human Fertility Collection from 1917, scaled to census
        fertility totals before that, then United Nations World Population Prospects 2024 from 1950. Mortality is the
        chance of dying at each age in that year, shown as deaths per 1,000 people. Life expectancy is the years
        still ahead at that age. From 1950 both come from the UN life tables. Earlier years keep the historical US
        life expectancy at birth, with more of the deaths placed at working ages so the age structure stays near the
        census.
      </p>
    </section>
  );
}

function SexKey({ side }: { side: "left" | "right" }) {
  const x = side === "left" ? LEFT + 64 : WIDTH - RIGHT - 92;
  return (
    <>
      <text className="tick-label male-key" x={x} y={TOP + 14}>
        Male
      </text>
      <text className="tick-label female-key" x={x + 44} y={TOP + 14}>
        Female
      </text>
    </>
  );
}

function Curve({
  label,
  max,
  ticks,
  xTicks,
  xMin,
  xMax,
  wide = false,
  children,
}: {
  label: string;
  max: number;
  ticks: number[];
  xTicks: number[];
  xMin: number;
  xMax: number;
  wide?: boolean;
  children: ReactNode;
}) {
  return (
    <svg
      className={wide ? "drivers-chart is-wide" : "drivers-chart"}
      viewBox={`0 0 ${WIDTH} ${HEIGHT}`}
      role="img"
      aria-label={label}
    >
      <text className="driver-label" x={LEFT} y={12}>
        {label}
      </text>
      {ticks.map((tick) => (
        <g key={tick}>
          <line className="guide" x1={LEFT} x2={WIDTH - RIGHT} y1={yOf(tick, max)} y2={yOf(tick, max)} />
          <text className="tick-label" x={LEFT - 8} y={yOf(tick, max)} textAnchor="end">
            {tick}
          </text>
        </g>
      ))}
      {xTicks.map((tick) => (
        <text key={tick} className="tick-label" x={xOf(tick, xMin, xMax)} y={HEIGHT - 8} textAnchor="middle">
          {tick}
        </text>
      ))}
      {children}
    </svg>
  );
}

function linePoints(first: number, last: number, max: number, valueAt: (age: number) => number): string {
  const points: string[] = [];
  for (let age = first; age <= last; age += 1) points.push(`${xOf(age, first, last)},${yOf(valueAt(age), max)}`);
  return points.join(" ");
}

function xOf(age: number, xMin: number, xMax: number): number {
  return LEFT + ((age - xMin) / (xMax - xMin)) * (WIDTH - LEFT - RIGHT);
}

function yOf(value: number, max: number): number {
  const plot = HEIGHT - TOP - BOTTOM;
  return TOP + plot - (Math.max(0, value) / max) * plot;
}
