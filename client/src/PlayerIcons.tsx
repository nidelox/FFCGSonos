import type { ReactNode } from 'react'

function Icon({ children }: { children: ReactNode }) {
  return (
    <svg viewBox="0 0 24 24" aria-hidden="true" focusable="false" fill="currentColor"
      stroke="currentColor" strokeWidth="2" strokeLinecap="round">
      {children}
    </svg>
  )
}

export const PreviousIcon = () => (
  <Icon><path d="M6 6v12" fill="none" /><path d="M19 6v12L9 12z" stroke="none" /></Icon>
)
export const NextIcon = () => (
  <Icon><path d="M18 6v12" fill="none" /><path d="M5 6v12l10-6z" stroke="none" /></Icon>
)
export const PlayIcon = () => <Icon><path d="M8 5v14l11-7z" stroke="none" /></Icon>
export const PauseIcon = () => (
  <Icon><path d="M9 5v14M15 5v14" fill="none" strokeWidth="3.5" /></Icon>
)
export const VolumeIcon = () => (
  <Icon>
    <path d="M3 9v6h4l5 5V4L7 9z" stroke="none" />
    <path d="M15.5 8.5a5 5 0 0 1 0 7M18 6a8.5 8.5 0 0 1 0 12" fill="none" />
  </Icon>
)
export const MutedIcon = () => (
  <Icon>
    <path d="M3 9v6h4l5 5V4L7 9z" stroke="none" />
    <path d="m16 9 5 6m0-6-5 6" fill="none" />
  </Icon>
)
