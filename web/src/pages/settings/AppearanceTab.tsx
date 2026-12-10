import { type ReactNode, useSyncExternalStore } from "react";
import { Segmented, Slider, Switch } from "../../components/controls";
import { InfoDoodle } from "../../components/doodles";
import { TextButton, Unfold } from "../../components/pen";
import { copy } from "../../copy";
import {
  DEFAULT_PAPER_PREFS,
  type DotStyle,
  LIGHT_INTENSITY,
  PAPER_INTENSITY_MAX,
  PAPER_INTENSITY_MIN,
  type PaperEffects,
  presetOf,
  presetPrefs,
  resetPaperPrefs,
  usePaperPrefs,
  writePaperPrefs,
} from "../../lib/paper-prefs";
import { elementPoint, emitDotRipple, emitInkDrop, supportsWebGL2 } from "../../lib/paper-world";
import { SectionHeading } from "./SectionHeading";

const text = copy.settings.appearance;

const PRESETS = ["off", "light", "rich"] as const;
const DOT_STYLES: readonly DotStyle[] = ["breath", "repel", "ripple"];

function subscribeReducedMotion(onChange: () => void): () => void {
  if (typeof window === "undefined" || typeof window.matchMedia !== "function") {
    return () => {};
  }
  const query = window.matchMedia("(prefers-reduced-motion: reduce)");
  query.addEventListener("change", onChange);
  return () => query.removeEventListener("change", onChange);
}

function getReducedMotionSnapshot(): boolean {
  if (typeof window === "undefined" || typeof window.matchMedia !== "function") {
    return false;
  }
  return window.matchMedia("(prefers-reduced-motion: reduce)").matches;
}

function EffectRow({
  label,
  about,
  checked,
  disabled,
  action,
  extra,
  onChange,
}: {
  readonly label: string;
  readonly about: string;
  readonly checked: boolean;
  readonly disabled: boolean;
  readonly action?: ReactNode;
  readonly extra?: ReactNode;
  readonly onChange: (next: boolean) => void;
}) {
  return (
    <div className="flex flex-col gap-2 border-b border-dashed border-dot py-4 last:border-b-0">
      <div className="flex flex-wrap items-start justify-between gap-x-4 gap-y-2">
        <div className="flex min-w-0 flex-1 items-start gap-3.5">
          <Switch checked={checked} disabled={disabled} label={label} onChange={onChange} />
          <div className="min-w-0 flex-1">
            <p className="m-0 text-[15px] font-medium text-ink">{label}</p>
            <p className="mt-1 mb-0 text-[13.5px] leading-relaxed text-ink-muted">{about}</p>
          </div>
        </div>
        {action}
      </div>
      {extra}
    </div>
  );
}

/** Browser-local paper shader settings: saved in localStorage and applied immediately without touching config.yaml. */
export function AppearanceTab() {
  const prefs = usePaperPrefs();
  const reducedMotion = useSyncExternalStore(subscribeReducedMotion, getReducedMotionSnapshot, () => false);
  const webglReady = supportsWebGL2();
  const currentPreset = presetOf(prefs);
  const isDefault =
    prefs.enabled === DEFAULT_PAPER_PREFS.enabled &&
    Math.abs(prefs.intensity - DEFAULT_PAPER_PREFS.intensity) < 0.005 &&
    prefs.dotStyle === DEFAULT_PAPER_PREFS.dotStyle &&
    prefs.effects.dots === DEFAULT_PAPER_PREFS.effects.dots &&
    prefs.effects.daylight === DEFAULT_PAPER_PREFS.effects.daylight &&
    prefs.effects.ink === DEFAULT_PAPER_PREFS.effects.ink &&
    prefs.effects.patina === DEFAULT_PAPER_PREFS.effects.patina &&
    prefs.effects.rummage === DEFAULT_PAPER_PREFS.effects.rummage;

  const setEffect = (key: keyof PaperEffects, value: boolean) => {
    writePaperPrefs({
      ...prefs,
      enabled: true,
      effects: { ...prefs.effects, [key]: value },
    });
  };

  return (
    <div className="pen-enter mt-10 flex max-w-3xl flex-col gap-10">
      <section aria-labelledby="appearance-heading">
        <SectionHeading id="appearance-heading" about={text.lead}>
          {text.heading}
        </SectionHeading>

        {!webglReady && (
          <p role="status" className="mt-4 mb-0 flex items-start gap-2 text-sm text-amber-ink">
            <InfoDoodle className="mt-0.5 flex-none" />
            <span>{text.noWebGL}</span>
          </p>
        )}
        {webglReady && reducedMotion && (
          <p role="status" className="mt-4 mb-0 flex items-start gap-2 text-sm text-ink-soft">
            <InfoDoodle className="mt-0.5 flex-none" />
            <span>{text.reducedMotion}</span>
          </p>
        )}

        <div className="mt-6 flex flex-col gap-6">
          <div className="flex flex-wrap items-center gap-x-5 gap-y-3">
            <span className="text-sm text-ink-soft">{text.presetLabel}</span>
            <Segmented
              label={text.presetLabel}
              value={currentPreset === "custom" ? undefined : currentPreset}
              options={PRESETS.map((value) => ({ value, label: text.presets[value] }))}
              onChange={(value) => writePaperPrefs(presetPrefs(value))}
            />
            {currentPreset === "custom" && <span className="text-xs text-ink-muted">{text.customNote}</span>}
          </div>

          <div className={prefs.enabled ? "max-w-lg" : "max-w-lg opacity-50"}>
            <div className="mb-1.5 flex items-baseline justify-between text-sm text-ink-soft">
              <span>{text.intensityLabel}</span>
              <span className="font-mono text-[13px] text-ink tabular-nums">{Math.round(prefs.intensity * 100)}%</span>
            </div>
            <Slider
              label={text.intensityLabel}
              value={prefs.intensity}
              min={PAPER_INTENSITY_MIN}
              max={PAPER_INTENSITY_MAX}
              step={0.05}
              low={text.intensityLow}
              high={text.intensityHigh}
              mark={{ value: LIGHT_INTENSITY, label: text.intensityMark }}
              format={(value) => `${Math.round(value * 100)}%`}
              disabled={!prefs.enabled}
              onChange={(intensity) => writePaperPrefs({ ...prefs, enabled: true, intensity })}
            />
          </div>
        </div>
      </section>

      <section aria-labelledby="appearance-effects-heading">
        <SectionHeading id="appearance-effects-heading" about={text.effectsLead}>
          {text.effectsHeading}
        </SectionHeading>
        <div className="mt-4 flex flex-col">
          <EffectRow
            label={text.dotsLabel}
            about={text.dotsAbout}
            checked={prefs.enabled && prefs.effects.dots}
            disabled={!prefs.enabled}
            onChange={(value) => setEffect("dots", value)}
            extra={
              <Unfold open={prefs.enabled && prefs.effects.dots}>
                <div className="mt-1.5 flex flex-col gap-2 pl-15">
                  <div className="flex flex-wrap items-center gap-3">
                    <span className="text-xs text-ink-muted">{text.dotStyleLabel}</span>
                    <Segmented
                      label={text.dotStyleLabel}
                      value={prefs.dotStyle}
                      options={DOT_STYLES.map((value) => ({ value, label: text.dotStyles[value] }))}
                      onChange={(dotStyle) => writePaperPrefs({ ...prefs, enabled: true, dotStyle })}
                    />
                  </div>
                  <p className="m-0 text-xs text-ink-muted">{text.dotStyleHint[prefs.dotStyle]}</p>
                </div>
              </Unfold>
            }
          />

          <EffectRow
            label={text.daylightLabel}
            about={text.daylightAbout}
            checked={prefs.enabled && prefs.effects.daylight}
            disabled={!prefs.enabled}
            onChange={(value) => setEffect("daylight", value)}
          />

          <EffectRow
            label={text.inkLabel}
            about={text.inkAbout}
            checked={prefs.enabled && prefs.effects.ink}
            disabled={!prefs.enabled}
            onChange={(value) => setEffect("ink", value)}
            action={
              prefs.enabled &&
              prefs.effects.ink && (
                <TextButton
                  onClick={(event) => {
                    const pt = elementPoint(event.currentTarget);
                    emitInkDrop("forest", pt);
                    emitDotRipple(pt, 0.9);
                  }}
                >
                  {text.tryInk}
                </TextButton>
              )
            }
          />

          <EffectRow
            label={text.patinaLabel}
            about={text.patinaAbout}
            checked={prefs.enabled && prefs.effects.patina}
            disabled={!prefs.enabled}
            onChange={(value) => setEffect("patina", value)}
          />

          <EffectRow
            label={text.rummageLabel}
            about={text.rummageAbout}
            checked={prefs.enabled && prefs.effects.rummage}
            disabled={!prefs.enabled}
            onChange={(value) => setEffect("rummage", value)}
          />
        </div>

        <div className="mt-6">
          <TextButton disabled={isDefault} onClick={() => resetPaperPrefs()}>
            {text.reset}
          </TextButton>
        </div>
      </section>
    </div>
  );
}
