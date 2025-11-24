#!/usr/bin/env python3
import os
import re
import sys

def fix_imports_in_file(filepath):
    """Fix import ordering in a single C# file."""
    with open(filepath, 'r', encoding='utf-8') as f:
        content = f.read()

    lines = content.split('\n')

    # Find using statements
    using_lines = []
    using_indices = []
    first_using_idx = None
    last_using_idx = None

    for i, line in enumerate(lines):
        if line.strip().startswith('using ') and ';' in line:
            using_lines.append(line)
            using_indices.append(i)
            if first_using_idx is None:
                first_using_idx = i
            last_using_idx = i

    if not using_lines:
        return False  # No using statements found

    # Extract using namespaces
    system_usings = []
    other_usings = []

    for line in using_lines:
        if 'using System' in line:
            system_usings.append(line)
        else:
            other_usings.append(line)

    # Sort both groups by namespace (extract namespace from "using X;")
    def sort_key(line):
        # Extract namespace from "using X;" or "using X = Y;"
        match = re.search(r'using\s+([\w\.]+)', line)
        return match.group(1) if match else line

    system_usings.sort(key=sort_key)
    other_usings.sort(key=sort_key)

    # Check if already in correct order
    combined = system_usings + other_usings
    if combined == using_lines:
        return False  # Already correctly ordered

    # Replace the using block
    new_lines = lines[:first_using_idx]
    new_lines.extend(combined)
    new_lines.extend(lines[last_using_idx + 1:])

    # Write back
    with open(filepath, 'w', encoding='utf-8') as f:
        f.write('\n'.join(new_lines))

    return True

def process_directory(directory):
    """Process all .cs files in directory and subdirectories."""
    fixed_count = 0

    for root, dirs, files in os.walk(directory):
        for filename in files:
            if filename.endswith('.cs'):
                filepath = os.path.join(root, filename)
                if fix_imports_in_file(filepath):
                    print(f"Fixed: {filepath}")
                    fixed_count += 1

    return fixed_count

if __name__ == '__main__':
    src_pulse = '/Users/goloroden/Projekte/thenativeweb/pulse/src/Pulse'
    src_library = '/Users/goloroden/Projekte/thenativeweb/pulse/src/Pulse.LibraryDomain'

    print("Fixing import ordering in src/Pulse...")
    count1 = process_directory(src_pulse)

    print("\nFixing import ordering in src/Pulse.LibraryDomain...")
    count2 = process_directory(src_library)

    print(f"\nTotal files fixed: {count1 + count2}")
