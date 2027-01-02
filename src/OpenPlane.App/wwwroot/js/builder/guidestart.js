// The way into the guide "Your first plane" (guide.js), on the start screen and on the page with the starting planes.
import { icon } from '../icons.js';

export const guideButton = `<button type="button" class="gd-start"><span class="badge">${icon('plane')}</span><span><strong>Build your first plane</strong><span>Seven easy steps, from the first pick to the first flight. No experience needed.</span></span></button>`;
/** A new plane, the fighter, with the guide at its first step. */
export const buildFirstPlane = async () => (await import('../screens/build.js')).startFromTemplate('fighter', 'My first jet', { step: 'kind' });
