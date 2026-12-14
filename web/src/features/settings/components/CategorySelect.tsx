import React from 'react';
import type { FieldControlProps } from '../../../components/Field';
import type { FlatCategory } from '../lib/categoryTree';

interface Props extends FieldControlProps {
  options: FlatCategory[];
  value: number | null;
  /** Label of the empty choice. */
  emptyLabel: string;
  disabled?: boolean;
  onChange: (id: number | null) => void;
}

/** A select over the categories. Each option shows its path, kept for older nested payloads. */
export const CategorySelect: React.FC<Props> = ({ options, value, emptyLabel, onChange, ...rest }) => (
  <span className="select-wrap">
    <select
      {...rest}
      className="select"
      value={value ?? ''}
      onChange={(e) => onChange(e.target.value === '' ? null : Number(e.target.value))}
    >
      <option value="">{emptyLabel}</option>
      {options.map((o) => (
        <option key={o.category.id} value={o.category.id}>
          {o.path.join(' › ')}
        </option>
      ))}
    </select>
  </span>
);
