interface BrandMarkProps {
  readonly className?: string;
}

/** DomiBase mark: a solid "D" silhouette. Keep in sync with the favicon in index.html. */
export function BrandMark({ className }: BrandMarkProps) {
  return (
    <svg className={className} viewBox="0 0 24 24" aria-hidden="true" focusable="false">
      <path d="M4 3h6.2a9 9 0 0 1 0 18H4z" fill="currentColor" />
    </svg>
  );
}
