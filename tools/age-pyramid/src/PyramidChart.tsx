import { useRef, useState } from "react";
import type { KeyboardEvent, PointerEvent } from "react";
import {
  COHORTS,
  MAX_COUNT,
  density,
  formatInt,
  type Cohort,
  type CohortId,
  type Pyramid,
  type Sex,
} from "./model.ts";

const WIDTH = 900;
const HEIGHT = 640;
const CENTER = 450;
const GUTTER = 88;
const MALE_EDGE = CENTER - GUTTER / 2;
const FEMALE_EDGE = CENTER + GUTTER / 2;
const MAX_BAR = 336;
const PLOT_TOP = 44;
const PLOT_HEIGHT = 540;
const TOTAL_YEARS = COHORTS.reduce((sum, cohort) => sum + cohort.years, 0);

type Props = {
  pyramid: Pyramid;
  active: CohortId | null;
  editable: boolean;
  onActive: (id: CohortId | null) => void;
  onCount: (id: CohortId, sex: Sex, value: number) => void;
};

type Drag = {
  id: CohortId;
  sex: Sex;
  scale: number;
};

export function PyramidChart({ pyramid, active, editable, onActive, onCount }: Props) {
  const svgRef = useRef<SVGSVGElement>(null);
  const drag = useRef<Drag | null>(null);
  const [focusKey, setFocusKey] = useState<string | null>(null);
  const [gestureScale, setGestureScale] = useState<number | null>(null);
  const peak = Math.max(
    0,
    ...COHORTS.flatMap((cohort) => [
      density(pyramid[cohort.id].male, cohort.years),
      density(pyramid[cohort.id].female, cohort.years),
    ]),
  );
  const fitted = peak <= 0 ? 1000 : peak;
  const scale = gestureScale ?? fitted;
  const rows = bandRows();

  function applyPointer(
    event: PointerEvent<SVGRectElement>,
    cohort: Cohort,
    sex: Sex,
    axisScale: number,
  ) {
    const svg = svgRef.current;
    if (!svg) return;
    const x = clientToSvgX(svg, event.clientX);
    const span = sex === "male" ? MALE_EDGE - x : x - FEMALE_EDGE;
    const clamped = Math.min(MAX_BAR, Math.max(0, span));
    onCount(cohort.id, sex, (clamped / MAX_BAR) * axisScale * cohort.years);
  }

  function beginDrag(event: PointerEvent<SVGRectElement>, cohort: Cohort, sex: Sex) {
    if (!editable) return;
    try {
      event.currentTarget.setPointerCapture(event.pointerId);
    } catch {
      // Pointer capture is only available for a real pointer.
    }
    drag.current = { id: cohort.id, sex, scale: fitted };
    setGestureScale(fitted);
    applyPointer(event, cohort, sex, fitted);
  }

  function updateFromPointer(event: PointerEvent<SVGRectElement>, cohort: Cohort, sex: Sex) {
    const current = drag.current;
    if (!current || current.id !== cohort.id || current.sex !== sex) return;
    applyPointer(event, cohort, sex, current.scale);
  }

  function endDrag(event: PointerEvent<SVGRectElement>) {
    release(event, drag);
    setGestureScale(null);
  }

  function nudge(cohort: Cohort, sex: Sex, key: string, shiftKey: boolean) {
    if (!editable) return;
    if (key !== "ArrowLeft" && key !== "ArrowRight") return;
    const step = shiftKey ? 1000 : 100;
    const grow = (sex === "male" && key === "ArrowLeft") || (sex === "female" && key === "ArrowRight");
    const current = pyramid[cohort.id][sex];
    onCount(cohort.id, sex, current + (grow ? step : -step));
  }

  return (
    <svg
      ref={svgRef}
      className="pyramid"
      viewBox={`0 0 ${WIDTH} ${HEIGHT}`}
      role="group"
      aria-label="Age pyramid. Bar height is years in the band. Bar length is people per year of age."
    >
      <text className="axis-title male" x={MALE_EDGE - MAX_BAR} y={32}>
        Male
      </text>
      <text className="axis-title female" x={FEMALE_EDGE + MAX_BAR} y={32} textAnchor="end">
        Female
      </text>
      <text className="axis-note" x={CENTER} y={32} textAnchor="middle">
        Age
      </text>
      <line className="spine" x1={CENTER} y1={PLOT_TOP} x2={CENTER} y2={PLOT_TOP + PLOT_HEIGHT} />

      {rows.map(({ cohort, y, height }) => {
        const band = pyramid[cohort.id];
        const isActive = active === cohort.id;
        return (
          <g
            key={cohort.id}
            onMouseEnter={() => onActive(cohort.id)}
            onMouseLeave={() => onActive(null)}
          >
            <rect
              className={isActive ? "band-wash is-active" : "band-wash"}
              x={24}
              y={y}
              width={WIDTH - 48}
              height={height}
            />
            <Bar
              cohort={cohort}
              sex="male"
              count={band.male}
              y={y}
              height={height}
              scale={scale}
              editable={editable}
              focused={focusKey === `${cohort.id}-male`}
              onFocus={() => setFocusKey(`${cohort.id}-male`)}
              onBlur={() => setFocusKey(null)}
              onPointerDown={(event) => beginDrag(event, cohort, "male")}
              onPointerMove={(event) => updateFromPointer(event, cohort, "male")}
              onPointerUp={endDrag}
              onKeyDown={(event) => {
                if (event.key.startsWith("Arrow")) {
                  event.preventDefault();
                  nudge(cohort, "male", event.key, event.shiftKey);
                }
              }}
            />
            <Bar
              cohort={cohort}
              sex="female"
              count={band.female}
              y={y}
              height={height}
              scale={scale}
              editable={editable}
              focused={focusKey === `${cohort.id}-female`}
              onFocus={() => setFocusKey(`${cohort.id}-female`)}
              onBlur={() => setFocusKey(null)}
              onPointerDown={(event) => beginDrag(event, cohort, "female")}
              onPointerMove={(event) => updateFromPointer(event, cohort, "female")}
              onPointerUp={endDrag}
              onKeyDown={(event) => {
                if (event.key.startsWith("Arrow")) {
                  event.preventDefault();
                  nudge(cohort, "female", event.key, event.shiftKey);
                }
              }}
            />
            <text className="age-range" x={CENTER} y={y + height / 2} textAnchor="middle">
              {cohort.range}
            </text>
          </g>
        );
      })}

      <ScaleMarks scale={scale} />
      <text className="axis-caption" x={CENTER} y={HEIGHT - 18} textAnchor="middle">
        People per year of age
      </text>
    </svg>
  );
}

function Bar({
  cohort,
  sex,
  count,
  y,
  height,
  scale,
  editable,
  focused,
  onFocus,
  onBlur,
  onPointerDown,
  onPointerMove,
  onPointerUp,
  onKeyDown,
}: {
  cohort: Cohort;
  sex: Sex;
  count: number;
  y: number;
  height: number;
  scale: number;
  editable: boolean;
  focused: boolean;
  onFocus: () => void;
  onBlur: () => void;
  onPointerDown: (event: PointerEvent<SVGRectElement>) => void;
  onPointerMove: (event: PointerEvent<SVGRectElement>) => void;
  onPointerUp: (event: PointerEvent<SVGRectElement>) => void;
  onKeyDown: (event: KeyboardEvent<SVGRectElement>) => void;
}) {
  const inset = Math.min(2, height * 0.08);
  const barY = y + inset;
  const barHeight = Math.max(2, height - inset * 2);
  const width = (density(count, cohort.years) / scale) * MAX_BAR;
  const edge = sex === "male" ? MALE_EDGE : FEMALE_EDGE;
  const x = sex === "male" ? edge - width : edge;
  const trackX = sex === "male" ? MALE_EDGE - MAX_BAR : FEMALE_EDGE;
  const label = `${cohort.label}, ${sex}, ${formatInt(count)} people`;

  return (
    <g>
      <rect className="track" x={trackX} y={barY} width={MAX_BAR} height={barHeight} />
      <rect className={`bar ${sex}`} x={x} y={barY} width={Math.max(width, 0)} height={barHeight} />
      {focused && (
        <rect
          className="focus-ring"
          x={trackX - 2}
          y={barY - 2}
          width={MAX_BAR + 4}
          height={barHeight + 4}
        />
      )}
      {width > 78 && (
        <text
          className={`bar-value ${sex}`}
          x={sex === "male" ? x + 8 : x + width - 8}
          y={barY + barHeight / 2}
          textAnchor={sex === "male" ? "start" : "end"}
        >
          {formatInt(count)}
        </text>
      )}
      <rect
        className={editable ? "hit" : "hit is-locked"}
        x={trackX}
        y={y}
        width={MAX_BAR}
        height={height}
        tabIndex={editable ? 0 : -1}
        role="slider"
        aria-disabled={!editable}
        aria-label={label}
        aria-valuemin={0}
        aria-valuemax={MAX_COUNT}
        aria-valuenow={count}
        aria-valuetext={`${formatInt(count)} ${cohort.label}, ${sex}`}
        onFocus={onFocus}
        onBlur={onBlur}
        onPointerDown={onPointerDown}
        onPointerMove={onPointerMove}
        onPointerUp={onPointerUp}
        onPointerCancel={onPointerUp}
        onKeyDown={onKeyDown}
      />
    </g>
  );
}

function ScaleMarks({ scale }: { scale: number }) {
  const ticks = [0.5, 1];
  const y = PLOT_TOP + PLOT_HEIGHT + 22;
  return (
    <g className="ticks">
      {ticks.map((fraction) => {
        const value = scale * fraction;
        const offset = fraction * MAX_BAR;
        return (
          <g key={fraction}>
            <text x={MALE_EDGE - offset} y={y} textAnchor="middle">
              {formatTick(value)}
            </text>
            <text x={FEMALE_EDGE + offset} y={y} textAnchor="middle">
              {formatTick(value)}
            </text>
          </g>
        );
      })}
    </g>
  );
}

function bandRows(): { cohort: Cohort; y: number; height: number }[] {
  let y = PLOT_TOP;
  return [...COHORTS].reverse().map((cohort) => {
    const height = (cohort.years / TOTAL_YEARS) * PLOT_HEIGHT;
    const row = { cohort, y, height };
    y += height;
    return row;
  });
}

function formatTick(value: number): string {
  if (value >= 100) return formatInt(value);
  return value.toLocaleString("en-US", { maximumFractionDigits: 1 });
}

function clientToSvgX(svg: SVGSVGElement, clientX: number): number {
  const point = svg.createSVGPoint();
  point.x = clientX;
  const matrix = svg.getScreenCTM();
  if (!matrix) return clientX;
  return point.matrixTransform(matrix.inverse()).x;
}

function release(event: PointerEvent<SVGRectElement>, drag: { current: Drag | null }) {
  if (event.currentTarget.hasPointerCapture(event.pointerId)) {
    event.currentTarget.releasePointerCapture(event.pointerId);
  }
  drag.current = null;
}
