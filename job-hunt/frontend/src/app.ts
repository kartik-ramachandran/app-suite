/** This app's name, icon and pages (the header reads it). */
export const APP = {
  title: 'Job Hunt',
  icon: 'bi-briefcase',
  tagline: 'Tailor your CV to a job ad without inventing anything, track every application, and practise your interview answers out loud.',
  nav: [
    { to: '/applications', label: 'Applications', icon: 'bi-kanban' },
    { to: '/cvs', label: 'CVs', icon: 'bi-file-earmark-text' },
    { to: '/ads', label: 'Job ads', icon: 'bi-newspaper' },
    { to: '/tailor', label: 'Tailor', icon: 'bi-magic' },
    { to: '/practice', label: 'Interview practice', icon: 'bi-mic' },
  ],
} as const
