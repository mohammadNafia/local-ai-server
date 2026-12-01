import { Fragment } from 'react';
import { parseBlocks, type Inline } from './format';

function Spans({ spans }: { spans: Inline[] }) {
  return (
    <>
      {spans.map((s, i) =>
        s.kind === 'code' ? <code key={i}>{s.text}</code> : s.kind === 'bold' ? <strong key={i}>{s.text}</strong> : <Fragment key={i}>{s.text}</Fragment>,
      )}
    </>
  );
}

/** Renders model text safely (React escapes every string; no innerHTML). */
export function FormattedText({ text }: { text: string }) {
  const blocks = parseBlocks(text);
  return (
    <div className="md">
      {blocks.map((b, i) => {
        switch (b.kind) {
          case 'code':
            return (
              <pre key={i}>
                <code>{b.text}</code>
              </pre>
            );
          case 'heading':
            return (
              <p key={i} className="md-h">
                <Spans spans={b.text} />
              </p>
            );
          case 'list': {
            const Tag = b.ordered ? 'ol' : 'ul';
            return (
              <Tag key={i}>
                {b.items.map((it, j) => (
                  <li key={j}>
                    <Spans spans={it} />
                  </li>
                ))}
              </Tag>
            );
          }
          default:
            return (
              <p key={i}>
                {b.lines.map((l, j) => (
                  <Fragment key={j}>
                    {j > 0 && <br />}
                    <Spans spans={l} />
                  </Fragment>
                ))}
              </p>
            );
        }
      })}
    </div>
  );
}
