import styled from 'styled-components';

export const LiveEvents = styled.div`
  .page-icon {
    vertical-align: middle;
    margin-right: 0.25rem;
  }

  .back {
    margin: 0 0 0.5rem 0.5rem;
  }

  > div > .empty,
  .live-events-layout {
    padding: 0 1rem 1rem 1rem;
  }

  /* An event fills the page height: the transcript takes the space left and scrolls on its own. */
  @media (min-width: 901px) {
    &.event-view {
      height: 100%;
      display: flex;
      flex-direction: column;

      > .page-section {
        flex: 1 1 auto;
        min-height: 0;
      }

      .live-events-layout {
        flex: 1 1 auto;
        min-height: 0;
        align-items: stretch;
      }

      .event-detail {
        display: flex;
        flex-direction: column;
        min-height: 0;
      }

      .live-transcript {
        flex: 1 1 auto;
        min-height: 18rem;
        display: flex;
        flex-direction: column;
      }

      .live-transcript .transcript-lines {
        flex: 1 1 auto;
        min-height: 0;
        max-height: none;
      }

      aside {
        min-height: 0;
        overflow-y: auto;
      }
    }
  }

  .live-events-layout {
    display: grid;
    grid-template-columns: minmax(0, 2fr) minmax(16rem, 1fr);
    gap: 1.5rem;
    align-items: start;

    @media (max-width: 900px) {
      grid-template-columns: minmax(0, 1fr);
    }
  }

  h2 {
    font-size: 1.1rem;
    margin: 1rem 0 0.5rem 0;
    border-bottom: 1px solid ${(props) => props.theme.css.lineTertiaryColor ?? '#ccc'};
  }

  .empty,
  .hint {
    color: #6b6b6b;
  }

  .event-card {
    font: inherit;
    color: inherit;
    display: block;
    width: 100%;
    text-align: left;
    background: #fff;
    border: 1px solid #ddd;
    border-left: 4px solid #ddd;
    border-radius: 4px;
    padding: 0.6rem 0.8rem;
    margin-bottom: 0.5rem;
    cursor: pointer;

    &:hover,
    &:focus-visible {
      border-color: ${(props) => props.theme.css.primaryColor ?? '#003366'};
    }

    &.live {
      border-left-color: #d8292f;
    }

    .event-name {
      font-weight: 600;
    }
  }

  .event-description {
    color: #444;
    margin-top: 0.25rem;
  }

  .status {
    color: #555;

    &.live {
      color: #d8292f;
      font-weight: 700;
    }

    .dot {
      display: inline-block;
      width: 0.6rem;
      height: 0.6rem;
      border-radius: 50%;
      background: #d8292f;
      margin-right: 0.15rem;
      animation: live-pulse 1.5s infinite;
    }
  }

  @keyframes live-pulse {
    50% {
      opacity: 0.3;
    }
  }

  .event-heading {
    margin-bottom: 0.75rem;
  }

  .live-player {
    audio {
      width: 100%;
    }

    .player-status {
      color: #6b6b6b;
    }
  }

  .alerts {
    margin: 0.75rem 0;

    .alert {
      background: #fff8e1;
      border-left: 4px solid #fcba19;
      padding: 0.4rem 0.75rem;
      margin-bottom: 0.25rem;
    }
  }

  .live-transcript {
    position: relative;
    margin-top: 0.75rem;

    .transcript-lines {
      max-height: 60vh;
      overflow-y: auto;
      border: 1px solid #ddd;
      border-radius: 4px;
      padding: 0.5rem 0.75rem;
      background: #fff;
    }

    .transcript-line {
      display: flex;
      gap: 0.75rem;
      padding: 0.3rem 0;
      line-height: 1.5;

      &.interim {
        color: #777;
        font-style: italic;
      }
    }

    .transcript-time {
      flex: 0 0 5.5rem;
      color: #6b6b6b;
      padding-top: 0.15rem;
    }

    mark {
      background: #fcba19;
      color: #000;
      padding: 0 0.1rem;
      border-radius: 2px;
    }

    .return-to-live {
      position: absolute;
      right: 1rem;
      bottom: 1rem;
      border: none;
      border-radius: 1rem;
      padding: 0.3rem 0.8rem;
      background: #d8292f;
      color: #fff;
      cursor: pointer;
    }
  }

  .keyword-form .color-field {
    display: flex;
    align-items: center;
    flex-wrap: wrap;
    gap: 0.5rem;
    margin-bottom: 0.5rem;

    .field-label {
      margin: 0;
    }

    input[type='color'] {
      width: 3rem;
      height: 2rem;
      padding: 0.1rem;
      border: 1px solid #ccc;
      border-radius: 4px;
      background: #fff;
      cursor: pointer;
    }
  }

  .keyword-groups {
    .panel-header {
      display: flex;
      justify-content: space-between;
      align-items: center;
      gap: 0.5rem;

      h2 {
        flex: 1;
      }
    }

    .keyword-group {
      border: 1px solid #ddd;
      border-radius: 4px;
      padding: 0.5rem 0.75rem;
      margin-bottom: 0.5rem;
      background: #fff;

      /* An off group is dimmed, its switch stays clear. */
      &.disabled .group-name,
      &.disabled .keywords,
      &.disabled .group-meta {
        opacity: 0.6;
      }
    }

    .group-header {
      display: flex;
      align-items: center;
      gap: 0.5rem;

      .group-name {
        font-weight: 600;
        flex: 1;
      }

      .group-actions {
        display: flex;
        align-items: center;
        gap: 0.75rem;
      }

      .group-toggle {
        cursor: pointer;
      }
    }

    .badge {
      border-radius: 0.75rem;
      padding: 0 0.5rem;
      background: #eee;

      &.alerted {
        background: #fcba19;
      }
    }

    .keywords {
      display: flex;
      flex-wrap: wrap;
      gap: 0.25rem;
      margin: 0.35rem 0;

      .keyword {
        background: #e7eef7;
        border-radius: 0.75rem;
        padding: 0 0.6rem;
      }
    }

    .group-meta {
      color: #6b6b6b;
    }

    .field-label {
      font-weight: 600;
      display: block;
      margin-top: 0.5rem;
    }

    .keyword-rows {
      margin-bottom: 0.5rem;
      display: flex;
      flex-direction: column;
      gap: 0.25rem;
      align-items: flex-start;
    }

    .field-row {
      display: flex;
      align-items: center;
      gap: 0.5rem;
      width: 100%;

      > div:first-child {
        flex: 1;
      }
    }

    .error {
      color: #d8292f;
    }

    .form-actions {
      display: flex;
      gap: 0.5rem;
      margin-top: 0.75rem;
    }

    .keyword-subscribers {
      margin-top: 1rem;

      ul {
        list-style: none;
        padding: 0;
        margin: 0.25rem 0;
      }

      li {
        display: flex;
        justify-content: space-between;
        align-items: center;
        padding: 0.2rem 0;

        &.unsubscribed {
          opacity: 0.5;
        }
      }

      .email {
        color: #6b6b6b;
        margin-left: 0.25rem;
      }
    }
  }

  &.event-view {
    > .page-section {
      border-radius: 12px;
    }

    .event-heading .status.live {
      display: inline-block;
      padding: 0.25rem 0.65rem;
      border: 1px solid ${(props) => props.theme.css.lineTertiaryColor};
      border-radius: 999px;
      background: ${(props) => props.theme.css.highlightSecondary};
      color: ${(props) => props.theme.css.fPrimaryColor};
    }

    .event-heading .status.live .dot {
      background: ${(props) => props.theme.css.fRedColor};
    }

    .live-player {
      padding: 0.65rem;
      border: 1px solid ${(props) => props.theme.css.lineTertiaryColor};
      border-radius: 12px;
      background: linear-gradient(
        135deg,
        ${(props) => props.theme.css.bkTertiary},
        ${(props) => props.theme.css.highlightSecondary} 75%
      );

      audio {
        display: block;
      }

      .player-status {
        margin-top: 0.35rem;
        color: ${(props) => props.theme.css.iconTertiaryColor};
      }
    }

    .keyword-groups .keyword-group {
      border-color: ${(props) => props.theme.css.lineTertiaryColor};
      border-radius: 10px;
    }

    .alerts .alert {
      border-radius: 8px;
    }

    .live-transcript {
      border: 1px solid ${(props) => props.theme.css.lineTertiaryColor};
      border-radius: 12px;
      background: ${(props) => props.theme.css.bkWhite};
      color: ${(props) => props.theme.css.fPrimaryColor};

      .transcript-lines {
        border: 0;
        border-radius: inherit;
        padding: 0.5rem;
        scrollbar-gutter: stable;
      }

      .transcript-lines:focus-visible {
        outline: 2px solid ${(props) => props.theme.css.linkPrimaryColor};
        outline-offset: -3px;
      }

      .transcript-line {
        padding: 0.4rem 0.5rem;
        border-left: 3px solid transparent;
        border-radius: 6px;
      }

      .transcript-line.newest {
        border-left-color: ${(props) => props.theme.css.linkPrimaryColor};
        background: ${(props) => props.theme.css.highlightSecondary};
      }

      .transcript-line.interim {
        color: ${(props) => props.theme.css.fPrimaryColor};
        /* Retain the existing italic treatment; avoid low-contrast text. */
      }

      .transcript-time {
        padding-top: 0;
        color: ${(props) => props.theme.css.iconTertiaryColor};
        font-variant-numeric: tabular-nums;
        white-space: nowrap;
      }

      .transcript-text {
        min-width: 0;
        overflow-wrap: anywhere;
      }

      .interim-state {
        display: flex;
        flex-direction: column;
        gap: 0.2rem;
        color: ${(props) => props.theme.css.linkPrimaryColor};
        font-style: normal;
      }

      .listening-dots {
        display: inline-flex;
        align-items: center;
        gap: 3px;
        height: 0.5rem;

        i {
          width: 4px;
          height: 4px;
          border-radius: 50%;
          background: currentColor;
        }
      }

      mark {
        border-radius: 4px;
      }

      .transcript-actions {
        box-sizing: border-box;
        display: flex;
        flex: 0 0 auto;
        align-items: center;
        justify-content: flex-end;
        min-height: 3.5rem;
        padding: 0.35rem 0.65rem;
        border-top: 1px solid ${(props) => props.theme.css.lineTertiaryColor};
        border-radius: 0 0 12px 12px;
        background: ${(props) => props.theme.css.highlightSecondary};
      }

      .following-live {
        color: ${(props) => props.theme.css.iconTertiaryColor};
      }

      .return-to-live {
        position: static;
        box-sizing: border-box;
        min-height: 2.5rem;
        padding: 0.35rem 0.85rem;
        border-radius: 999px;
        font: inherit;
        font-weight: 600;
        background: ${(props) => props.theme.css.linkPrimaryColor};
        color: ${(props) => props.theme.css.fPrimaryInvertColor};
        box-shadow: ${(props) => props.theme.css.boxShadow};

        &:hover {
          background: ${(props) => props.theme.css.linkPrimaryHoverColor};
        }

        &:focus-visible {
          outline: 2px solid ${(props) => props.theme.css.linkPrimaryColor};
          outline-offset: 3px;
        }
      }
    }

    @media (prefers-reduced-motion: no-preference) {
      .transcript-line.newest {
        animation: event-view-line-in 160ms ease-out;
      }

      .listening-dots i {
        animation: event-view-listening 1.2s ease-in-out 2;
      }

      .listening-dots i:nth-child(2) {
        animation-delay: 120ms;
      }

      .listening-dots i:nth-child(3) {
        animation-delay: 240ms;
      }

      .return-to-live {
        transition: background-color 140ms ease;
      }

      .alerts .alert {
        animation: event-view-line-in 200ms ease-out;
      }
    }
  }

  @keyframes event-view-line-in {
    from {
      opacity: 0;
      transform: translateY(4px);
    }
    to {
      opacity: 1;
      transform: translateY(0);
    }
  }

  @keyframes event-view-listening {
    0%,
    100% {
      opacity: 0.6;
      transform: translateY(0);
    }
    50% {
      opacity: 1;
      transform: translateY(-2px);
    }
  }
`;
