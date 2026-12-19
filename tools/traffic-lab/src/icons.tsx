const paths = {
  inspect: 'M4 3l16.5 8-7 2.5L11 21z',
  employment: 'M9 21V4a1 1 0 0 1 1-1h9a1 1 0 0 1 1 1v17M9 10H4v11m-2 0h20M13 7h3m-3 4h3m-3 4h3m-2 6v-2',
  commercial: 'M4 10v10h16V10M2 9l2.5-5h15L22 9a3.3 3.3 0 0 1-6.6 0 3.4 3.4 0 0 1-6.8 0A3.3 3.3 0 0 1 2 9zM9 20v-5h6v5',
  erase: 'M11 20H7l-4.4-4.4a2 2 0 0 1 0-2.8l9.8-9.7a2 2 0 0 1 2.8 0l5.5 5.5a2 2 0 0 1 0 2.8L12 20m-5.8-11 8.3 8.3M7 20h15',
  reset: 'M3 4v6h6M3.3 10a9 9 0 1 1 2 8',
  undo: 'M9 5 3 11l6 6M3 11h11a6 6 0 0 1 6 6v2',
  redo: 'M15 5l6 6-6 6m6-6H10a6 6 0 0 0-6 6v2',
  target: 'M21 12a9 9 0 1 1-18 0 9 9 0 0 1 18 0zM1 12h5m12 0h5M12 1v5m0 12v5m2-11a2 2 0 1 1-4 0 2 2 0 0 1 4 0z',
  direct: 'M5 19 19 5M7 5h12v12',
  grid: 'M5 19V9h15m-5-5 5 5-5 5',
  minus: 'M5 12h14',
  plus: 'M5 12h14M12 5v14',
  city: 'M3 3h7v7H3zM14 3h7v7h-7zM3 14h7v7H3zM14 14h7v7h-7z',
}

export function Icon({ name, size = 18 }: { name: keyof typeof paths, size?: number }) {
  return <svg width={size} height={size} viewBox="0 0 24 24" fill="none" stroke="currentColor"
    strokeWidth="1.85" strokeLinecap="round" strokeLinejoin="round" aria-hidden="true">
    <path d={paths[name]} />
  </svg>
}

export function Logo() {
  return <svg width="35" height="35" viewBox="0 0 36 36" aria-hidden="true">
    <rect width="36" height="36" rx="9" fill="#132f40"/>
    <path d="M18 5 29 11 18 17 7 11Z" fill="#83e9d5"/>
    <path d="M7 13 17 18.5V30L7 24.5Z" fill="#fff"/>
    <path d="M19 18.5 29 13v11.5L19 30Z" fill="#29baaa"/>
  </svg>
}
