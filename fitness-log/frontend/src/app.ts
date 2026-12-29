/** This app's name, icon and pages (the header reads it). */
export const APP = {
  title: 'Fitness Log',
  icon: 'bi-activity',
  tagline: 'Log workouts, see estimated maxes, pace and records over time, and your Kitchen Manager meals beside your training. A log, not advice.',
  nav: [
    { to: '/workouts', label: 'Workouts', icon: 'bi-journal-text' },
    { to: '/progress', label: 'Progress', icon: 'bi-graph-up' },
    { to: '/weight', label: 'Body weight', icon: 'bi-speedometer2' },
    { to: '/food', label: 'Food & activity', icon: 'bi-egg-fried' },
  ],
} as const

export const SECTIONS = ['workouts', 'progress', 'weight', 'food'] as const
