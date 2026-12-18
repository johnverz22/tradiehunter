import React from 'react';
import { Badge } from '../../../components/Badge';
import { formatDate } from '../../../utils/format';
import { dueBand } from '../lib/feeStatements';

/** Due date with its state in words as well as colour: Overdue, Due soon, or the plain date. */
export const DueBadge: React.FC<{
  status: string;
  dueAtUtc: string;
  balance: number;
}> = ({ status, dueAtUtc, balance }) => {
  const band = dueBand({ status, dueAtUtc, balance });
  const date = formatDate(dueAtUtc);
  if (band === 'overdue')
    return (
      <Badge tone="danger" dot>
        Overdue · {date}
      </Badge>
    );
  if (band === 'soon')
    return (
      <Badge tone="warn" dot>
        Due soon · {date}
      </Badge>
    );
  return <span className="muted">{date}</span>;
};
