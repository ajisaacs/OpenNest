# Report a problem

There are two ways to report a problem with OpenNest. Which one to use depends on whether
you need to send a nest or drawing that shouldn't be public.

| What you have | Where to send it |
| --- | --- |
| A nest, drawing or program from real work | Email [opennest.support@gmail.com](mailto:opennest.support@gmail.com?subject=OpenNest%20problem) |
| A bug or an idea you can describe without private files | [Open an issue on GitHub](https://github.com/ajisaacs/OpenNest/issues/new/choose) |

**GitHub issues are public.** A `.nest` file holds the part drawings and can hold customer
names, part numbers and job numbers. Email it instead of attaching it to an issue, and
check screenshots for the same details.

## Send a problem nest

1. Save the nest as it is when the problem shows. Use **File > Save Copy as .nest File...**
   to write a copy you can attach.
2. Email the copy to
   [opennest.support@gmail.com](mailto:opennest.support@gmail.com?subject=OpenNest%20problem) with:
    - what you did, step by step
    - what you expected to happen
    - what happened instead, with the exact text of any message
    - your OpenNest version, from **Help > About OpenNest**
    - a screenshot, if it helps show the problem

Put the word **OpenNest** in the subject, such as "OpenNest problem", "OpenNest request" or
"OpenNest support", so your email doesn't end up in spam. The email links on this page fill
it in for you.

If the problem is in a posted program, attach the program too and name the machine. If a
drawing won't import correctly, attach the DXF, DWG or SVG file.

Only send files you're allowed to share. Support is best effort, so there's no guaranteed
reply time. Don't run a program you have doubts about while you wait.

## Hide customer names and part numbers

If you can't send the real names, send a package instead of the `.nest` file:

1. Choose **File > Export Package...** and type a **Package name** that gives nothing away.
2. Tick **Replace part numbers with generic ones**.
3. Tick **Replace the customer with** and leave the name blank. This also hides the nest
   name and job number.
4. Leave **Etch marks in the part files and reports** unticked, because an etched part
   number would give the real one away.
5. Email the zip. Keep the **Original Names - INTERNAL** Excel file saved beside it to
   yourself.

A package holds the part drawings, a part list and the nest report. The part shapes are
still the real ones, so email it rather than attaching it to a public issue.

It doesn't hold the `.nest` file, so the exact layout, lead-ins and cutting plan can't be
opened from it. It's usually enough for a problem with a drawing or with Auto Nest. For a
problem with cutting or a posted program, we may still need the `.nest` file. Say in your
email what you can't share. See
[Save and export](nest-settings.md#export) for everything a package can include.

## What happens to your files

- Your files are used to find and fix the problem. They're never published or added to the
  public OpenNest repository.
- We ask before keeping a nest to test later versions against. If you say no, it isn't
  kept for that.
- An AI assistant helps read support email and may help examine the files you attach, so
  their contents can be processed by outside AI services. If your files can't be shared
  that way, don't send them. Describe the problem first and ask what else would help.
