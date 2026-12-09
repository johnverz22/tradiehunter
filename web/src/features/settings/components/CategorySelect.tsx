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

/** A select over the category tree. Each option shows its full path, so depth never relies on indent. */
export const CategorySelect: React.FC<Props> = ({ options, value, emptyLabel, onChange, ...rest }) => (
  <select
    {...rest}
    className="field"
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
);
