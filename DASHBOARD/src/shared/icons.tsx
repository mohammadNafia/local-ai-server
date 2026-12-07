/**
 * The one icon set for Miles: Phosphor (MIT, https://phosphoricons.com). One library, one stroke:
 * "regular" by default, "bold" for emphasis, "fill" for the active item (the current page in the sidebar).
 * Icons are decorative next to their text, so they are aria-hidden; an icon-only button carries its own aria-label.
 * Import icons from here, not from the package, so the set stays small and consistent.
 */
import type { ReactNode } from 'react';
import { IconContext } from '@phosphor-icons/react';

export {
  ArrowClockwise,
  ArrowRight,
  ChartBar,
  ChatCircleText,
  Check,
  Code,
  DeviceMobile,
  DownloadSimple,
  GearSix,
  Globe,
  House,
  Lightbulb,
  Lightning,
  List,
  MagnifyingGlass,
  Pause,
  PencilSimpleLine,
  Play,
  SignOut,
  Stack,
  Star,
  Stop,
  X,
} from '@phosphor-icons/react';
export type { Icon as IconType } from '@phosphor-icons/react';

/** Defaults for every icon below it: 1.15em tracks the text size, so icons line up in buttons, badges and the nav. */
export function IconDefaults({ children }: { children: ReactNode }) {
  return (
    <IconContext.Provider value={{ size: '1.15em', weight: 'regular', mirrored: false, 'aria-hidden': true } as never}>
      {children}
    </IconContext.Provider>
  );
}
