/** This app's name, icon and pages (the header reads it). */
export const APP = {
  title: 'Contract Explainer',
  icon: 'bi-file-earmark-check',
  tagline: 'Upload a lease, employment contract, membership or any agreement: the terms in plain language, the key dates and notice deadlines, and the points worth asking about, each tied to the exact words.',
  nav: [
    { to: '/contracts', label: 'Contracts', icon: 'bi-file-earmark-text' },
  ],
} as const
